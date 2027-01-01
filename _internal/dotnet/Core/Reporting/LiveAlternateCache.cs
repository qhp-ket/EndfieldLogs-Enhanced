using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

/// <summary>
/// The live summary is a projection of the ordinary ledger. All requested views
/// consume one causally ordered resource stream. Full reports keep their per-hit path.
/// </summary>
internal sealed class LiveAlternateCache
{
    internal const int Stride = 32, Capacity = 6;
    private sealed record Checkpoint(int Hits, Totals Total);
    private sealed record Totals(ResourceWeights Policy, Dictionary<string, double> Changes, ContributionSources Sources)
    {
        internal Totals(ResourceWeights weights) : this(weights, new(StringComparer.Ordinal), new([], weights.Views.UsesResources(), true)) { }

        internal AlternateContributions Project(IReadOnlyDictionary<string, double> ordinary)
        {
            var totals = new Dictionary<string, double>(ordinary, StringComparer.Ordinal);
            foreach (var (actor, change) in Changes) totals[actor] = totals.GetValueOrDefault(actor) + change;
            return new(totals, Sources, new Dictionary<int, EvidenceObject>());
        }
    }

    private readonly LiveResourceHistory provenance = new();
    private readonly Dictionary<AttributionViews, List<Checkpoint>> views = [];
    private ResourceWeights? demand;
    private bool fresh;
    internal long SupportPasses { get; private set; }
    internal long ProjectedHits { get; private set; }
    internal long ResolvedHits => provenance.ResolvedHits;
    internal long Rewinds => provenance.Rewinds;
    internal int ResumedAt { get; private set; }

    internal void Invalidate(int prefix)
    {
        provenance.Invalidate(prefix);
        foreach (var history in views.Values) Trim(history, prefix);
        fresh = false;
    }

    private static void Trim(List<Checkpoint> history, int limit)
    {
        while (history.Count > 0 && history[^1].Hits > limit) history.RemoveAt(history.Count - 1);
    }

    internal AlternateContributions Summary(ResourceEvidence evidence, ResourceWeights requested, AttributionViews view)
    {
        if (!fresh || demand != requested)
        {
            Update(evidence, requested);
            demand = requested;
            fresh = true;
        }
        return views[view][^1].Total.Project(evidence.Ordinary.Totals);
    }

    // Keep one policy per view, including dormant views. Equal frontiers share
    // the self-buff calculation, but adding a view never replays an existing one.
    private void Update(ResourceEvidence evidence, ResourceWeights requested)
    {
        var ordinary = evidence.Ordinary;
        var count = ordinary.Hits.Count;
        if (requested.Views.UsesResources() && requested.ProviderShare > 0)
        {
            var limit = provenance.Prepare(evidence, requested);
            foreach (var (view, history) in views)
                if (view.UsesResources()) Trim(history, limit);
        }
        ResumedAt = count;
        foreach (var policy in requested.Requested())
        {
            if (!views.TryGetValue(policy.Views, out var history)) views.Add(policy.Views, history = []);
            if (history.Count != 0 && history[^1].Total.Policy != policy) history.Clear();
            if (history.Count == 0) history.Add(new(0, new(policy)));
            ResumedAt = Math.Min(ResumedAt, history[^1].Hits);
        }
        var active = requested.Requested().Select(p => views[p.Views]).ToArray();
        for (var start = ResumedAt; start < count;)
        {
            var end = Math.Min(count, start + Stride - start % Stride);
            var advancing = active.Where(h => h[^1].Hits == start).ToArray();
            foreach (var history in active)
                if (history[^1].Hits > start) end = Math.Min(end, history[^1].Hits);
            var next = Append(start, advancing, ordinary, end);
            for (int i = 0; i < advancing.Length; i++)
            {
                var history = advancing[i];
                if (start % Stride != 0 || start == 0) history.RemoveAt(history.Count - 1);
                history.Add(new(end, next[i]));
                if (history.Count > Capacity + (end % Stride == 0 ? 0 : 1)) history.RemoveAt(0);
            }
            start = end;
        }
    }

    private sealed record Pending(Totals Previous, DamageShareResult Root, ContributionSources Sources,
        ResourceAllocation.Transfer? Transfer)
    {
        internal Totals Finish()
        {
            var changes = new Dictionary<string, double>(Previous.Changes, StringComparer.Ordinal);
            foreach (var (owner, credit) in (Transfer?.Result ?? Root).Totals)
                changes[owner] = changes.GetValueOrDefault(owner) + credit;
            return new(Previous.Policy, changes, Previous.Sources.Plus(Sources));
        }
    }

    private Totals[] Append(int start, List<Checkpoint>[] advancing, DamageShareResult ordinary, int end)
    {
        var hits = new ReportHitInput[end - start];
        for (int i = 0; i < hits.Length; i++) hits[i] = ordinary.Hits[start + i];
        // Each projection adds changes to its input totals. A zero origin yields
        // just this chunk's corrections, separate from ordinary cumulative totals.
        var slice = ordinary with { Hits = hits, Totals = new Dictionary<string, double>() };
        DamageShareResult? self = null, direct = null, selfDirect = null;
        // A single demand fixes DirectPercent. Combined views additionally need scaled
        // resource metadata, which the corresponding support-only view never reads.
        var demandMask = AttributionViews.Ordinary;
        foreach (var history in advancing) demandMask |= history[^1].Total.Policy.Views;

        var pending = new Pending[advancing.Length];
        for (int i = 0; i < pending.Length; i++)
        {
            var before = advancing[i][^1].Total;
            var policy = before.Policy;
            var resources = policy.Views.UsesResources();
            var root = policy.Views.UsesSelf() ? self ??= SelfBuffAllocation.Apply(slice) : slice;
            if (policy.Views.UsesSupport())
            {
                ref var shared = ref (policy.Views.UsesSelf() ? ref selfDirect : ref direct);
                if (shared == null)
                {
                    var combined = policy.Views.UsesSelf() ? AttributionViews.SelfCombined : AttributionViews.Combined;
                    shared = SupportAllocation.Apply(root, policy.DirectPercent, (demandMask & combined) != 0);
                    SupportPasses++;
                }
                root = shared;
            }
            var sources = new ContributionSources(root.Hits, resources, summary: true);
            var transfer = resources && policy.ProviderShare > 0
                ? new ResourceAllocation.Transfer(root, sources, totalsOnly: true, policy.ProviderShare) : null;
            pending[i] = new(before, root, sources, transfer);
        }

        foreach (var view in pending)
            if (view.Transfer is { } transfer)
                for (int i = 0; i < hits.Length; i++)
                    transfer.Pay(i, provenance[start + i], provenance.Timeline);
        ProjectedHits += hits.Length;
        return pending.Select(part => part.Finish()).ToArray();
    }
}
