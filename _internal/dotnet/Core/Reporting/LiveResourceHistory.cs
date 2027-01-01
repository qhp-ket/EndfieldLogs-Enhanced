using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

// A single causal cursor serves every payout policy. Only changes to how a
// resource is acquired or consumed invalidate its provenance.
internal sealed class LiveResourceHistory
{
    private const int Stride = LiveAlternateCache.Stride, Capacity = LiveAlternateCache.Capacity;
    private sealed record Checkpoint(int Hits, ResourcePlayback Playback);
    private ResourceWeights? tracking;
    private int lastReference, unchanged;
    private IReadOnlyList<ResourceStamp> stamps = [];
    private ResourceTimeline timeline = null!;
    private Checkpoint? current;
    private readonly List<Checkpoint> history = [];
    private readonly List<ResourceResolution> results = [];
    internal ResourceResolution this[int index] => results[index];
    internal ResourceTimeline Timeline => timeline;
    internal long ResolvedHits { get; private set; }
    internal long Rewinds { get; private set; }
    internal void Invalidate(int prefix) => unchanged = Math.Min(unchanged, prefix);

    internal int Prepare(ResourceEvidence evidence, ResourceWeights requested)
    {
        var limit = Update(evidence, requested with { AttackerPercent = 50, DirectPercent = 50, Views = AttributionViews.Resource });
        unchanged = results.Count;
        return limit;
    }

    private int Update(ResourceEvidence evidence, ResourceWeights rules)
    {
        var nextStamps = evidence.Stamps ?? [];
        if (tracking != rules || timeline == null ||
            !timeline.Clock.TryAppend(stamps, nextStamps, Math.Max(lastReference, timeline.LastReference)))
        {
            current = null;
            history.Clear();
            lastReference = 0;
            tracking = rules;
            timeline = new(new ResourceClock(nextStamps));
        }
        stamps = nextStamps;
        timeline.Update(evidence.Records, evidence.Signals);
        var input = evidence.Ordinary.Hits;
        var limit = Math.Min(unchanged, input.Count);
        if (current != null && !CanResume(current, input, limit))
        {
            Rewinds++;
            current = null;
            while (history.Count != 0)
            {
                var saved = history[^1];
                if (CanResume(saved, input, limit))
                {
                    // Keep the anchor intact. A series of revisions in the same
                    // block must not progressively discard the older checkpoints.
                    current = saved with { Playback = saved.Playback.Fork() };
                    break;
                }
                history.RemoveAt(history.Count - 1);
            }
        }
        current ??= new(0, new(rules, timeline.Clock));
        var retained = current.Hits;
        if (retained < results.Count) results.RemoveRange(retained, results.Count - retained);
        if (retained == input.Count) return retained;

        // Split only a naturally ordered suffix. Reordered operations are one
        // atomic chunk so that no checkpoint can bisect a backwards dependency.
        var sorted = true;
        var lastOrder = current.Playback.LastOrder;
        for (int i = current.Hits; i < input.Count; i++)
        {
            var line = (int)Number(input[i].Evidence, "line_no");
            lastReference = Math.Max(lastReference, line);
            var order = timeline.Clock.Order(line);
            if (order < lastOrder) sorted = false;
            lastOrder = order;
        }

        while (current.Hits < input.Count)
        {
            var end = sorted ? Math.Min(input.Count, current.Hits + Stride - current.Hits % Stride) : input.Count;
            var playback = current.Playback;
            var first = current.Hits;
            for (int i = first; i < end; i++) results.Add(default);
            IEnumerable<int> indices = Enumerable.Range(first, end - first);
            if (!sorted) indices = indices.OrderBy(i => timeline.Clock.Order(Number(input[i].Evidence, "line_no")));
            foreach (var i in indices)
            {
                var hit = input[i].Evidence;
                results[i] = playback.Reach(hit, timeline).Capture(hit, timeline);
            }
            ResolvedHits += end - first;
            current = new(end, playback);
            if (end % Stride == 0 && input.Count - end < Capacity * Stride)
            {
                if (history.Count == Capacity) history.RemoveAt(0);
                history.Add(current with { Playback = current.Playback.Fork() });
            }
        }
        return retained;
    }

    private bool CanResume(Checkpoint saved, IReadOnlyList<ReportHitInput> hits, int limit)
    {
        if (saved.Hits > limit) return false;
        var playback = saved.Playback;
        if (playback.Position > timeline.Common ||
            playback.Position < timeline.Count && timeline[playback.Position].Order < playback.LastOrder) return false;
        for (var i = saved.Hits; i < hits.Count; i++)
            if (timeline.Clock.Order(Number(hits[i].Evidence, "line_no")) < playback.LastOrder) return false;
        return true;
    }

}
