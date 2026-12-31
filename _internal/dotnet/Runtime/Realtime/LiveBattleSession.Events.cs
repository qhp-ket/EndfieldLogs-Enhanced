using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Realtime;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Tracing;

namespace EndfieldLogs.Runtime.Realtime;

public delegate EvidenceObject? LiveEventCalculation(LiveEventBatch batch, LiveObserverClock? observer,
    bool summary, CancellationToken cancellationToken);

public sealed partial class LiveBattleSession
{
    private readonly Func<LiveEventCalculation>? eventCalculatorFactory;
    private readonly Func<long> eventWallClockMs;
    private readonly List<TraceEvent> events = [];
    private LiveEventCalculation? eventCalculator;
    private bool structuredInput;
    // Owned by calculatorGate, including capture of the next suffix while gate is held.
    private int consumedEvents;
    private sealed record EventRequest(LiveEventBatch Batch, LiveObserverClock? Observer);

    public void FeedEvent(TraceEvent item)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (eventCalculatorFactory is null) throw new InvalidOperationException("This live session has no event calculator");
            if (lines.Count > 0) throw new InvalidOperationException("Reset before switching live input formats");
            if (item.Type == "battle_timer" && Phase(item) == "reset")
            {
                ResetState(); structuredInput = true; return;
            }
            // Detach only newly appended evidence. No serialization or copy of the retained prefix is involved.
            item = CaptureEvent(item);
            structuredInput = true;
            Feed(new(item.CapturedAtMs, item.Type == "damage", EventContext(item),
                item.Type == "official_timer" && Phase(item) == "start", item.Type == "official_timer" && Phase(item) == "end",
                item.Type == "battle_timer" && Phase(item) == "start", item.Type == "battle_timer" && Phase(item) == "end",
                item.Type == "skill_cast" && Phase(item) == "start", item.Type == "clock_tick",
                (item.Data.Get("game_id") as EvidenceText)?.Value ?? ""), null, item);
        }
    }

    public void FeedEvents(IEnumerable<TraceEvent> source)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            foreach (var item in source) FeedEvent(item);
        }
    }

    private static string? Phase(TraceEvent item) => (item.Data.Get("phase") as EvidenceText)?.Value;
    private static bool EventContext(TraceEvent item) => item.Type is "dungeon" or "battle_result" or "squad" or "entity_stats"
        or "loadout_group" or "loadout_slot" or "loadout_stats" or "buff_start" or "buff_blackboard" or "buff_apply"
        or "buff_creation" or "buff_origin" or "buff_enable" or "buff_keyword" or "buff_reduce" or "buff_end"
        or "legacy_attribute_modifier" or "legacy_damage_modifier";
    private static bool EventBoundary(TraceEvent item) => item.Type == "battle_timer" && Phase(item) is "start" or "end" or "reset"
        || item.Type == "official_timer" && Phase(item) == "end";

    // A scene can publish the team's balance and controlled actor immediately before
    // the packet timer. The later challenge timer must retain that opening observation.
    private TraceEvent[] OpeningContext()
    {
        var boundary = events.FindLastIndex(EventBoundary);
        var packet = boundary >= 0 && events[boundary].Type == "battle_timer" && Phase(events[boundary]) == "start";
        var first = packet ? boundary : boundary + 1;
        if (packet)
            while (first > 0 && events[first - 1].CapturedAtMs == events[boundary].CapturedAtMs &&
                   !EventBoundary(events[first - 1])) first--;
        var sync = -1;
        for (var i = events.Count - 1; i >= first; i--)
        {
            var item = events[i];
            if (item.Type is "damage" or "official_timer" || lastClockMs - item.CapturedAtMs > 10_000) break;
            if (item.Type != "atb") continue;
            if (item.Data.Get("reason") is EvidenceText { Value: "SyncCurValue" } &&
                (item.CapturedAtMs == lastClockMs || packet && item.CapturedAtMs == events[boundary].CapturedAtMs))
                sync = i;
            break;
        }
        List<TraceEvent> kept = [];
        var talents = packet ? OpeningTalents(boundary) : null;
        var from = talents is { Count: > 0 } ? talents.Values.Min() : boundary;
        if (sync >= 0) from = Math.Min(from, sync);
        for (var i = from; i < boundary; i++)
        {
            var item = events[i];
            if (i == sync || talents != null && BuffId(item) is { } id &&
                talents.TryGetValue(id, out var applied) && i >= applied &&
                item.Type is "buff_apply" or "buff_start" or "buff_blackboard" or "buff_creation" or "buff_enable")
                kept.Add(item);
        }
        // Keep state transitions for starts in this prefix, never orphan ends from
        // a previous fight. Older traces store the creation proof as separate rows.
        HashSet<string> started = new(StringComparer.Ordinal);
        if (talents != null) started.UnionWith(talents.Keys);
        for (var i = boundary + 1; i < events.Count; i++)
        {
            var item = events[i];
            if (i != sync && !EventContext(item)) continue;
            if (item.Type is "buff_apply" or "buff_start" or "buff_creation" or "buff_origin"
                or "buff_enable" or "buff_keyword" or "buff_reduce" or "buff_end")
            {
                var uid = BuffId(item);
                if (item.Type is "buff_apply" or "buff_start")
                {
                    if (uid != null) started.Add(uid);
                }
                else if (uid == null || !started.Contains(uid)) continue;
                else if (item.Type == "buff_end") started.Remove(uid);
            }
            kept.Add(item);
        }
        return kept.ToArray();
    }

    private static string? BuffId(TraceEvent item) =>
        ((item.Data.Get("observation") as EvidenceObject ?? item.Data).Get("buff_inst_id") as EvidenceText)?.Value;

    // The packet timer and the challenge timer can both trim the opening.
    // Only carry these active, self-targeted talents from the current spawn.
    private Dictionary<string, int>? OpeningTalents(int boundary)
    {
        var first = boundary;
        while (first > 0 && events[first - 1].Type != "damage" && !EventBoundary(events[first - 1])) first--;
        Dictionary<string, int>? active = null;
        for (int i = first; i < boundary; i++)
        {
            var item = events[i];
            if (item.Type is not ("buff_start" or "buff_apply" or "buff_end") ||
                BuffId(item) is not { Length: > 0 } id) continue;
            active?.Remove(id);
            if (item.Type != "buff_end" && AbilityTalents.IsPermanent((item.Data.Get("template") as EvidenceText)?.Value) &&
                item.Data.Get("source_actor_id") is EvidenceText { Value: not ("" or "0") } source &&
                item.Data.Get("target_id") == source)
                (active ??= new(StringComparer.Ordinal))[id] = i;
        }
        return active;
    }

    private void PreserveEventContext()
    {
        var kept = OpeningContext();
        events.Clear(); events.AddRange(kept);
    }

    public IReadOnlyList<TraceEvent> HistoryEventContext()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (lines.Count > 0) throw new InvalidOperationException("Legacy live input has line history context");
            return officialActive ? events.Where(item => item.Type != "damage").ToArray() : OpeningContext();
        }
    }

    private LiveObserverClock? ObserverClock(long? observerMs)
    {
        if (!officialActive || officialStartAbsMs is not { } start || hitCount <= 0 || closed) return null;
        var stamp = observerMs ?? (options.AlignToDataWatermark || !liveClockEnabled ? lastClockMs : eventWallClockMs());
        if (stamp is not { } clock) return null;
        if (observerMs is null && lastClockMs is { } latest && Math.Abs(clock - latest) > 300_000) clock = latest;
        var absolute = Math.Max(clock, lastHitAbsMs ?? long.MinValue);
        return new(absolute, Math.Max(absolute - start, 1));
    }

    private EventRequest CaptureEvents(LiveObserverClock? observer)
    {
        var after = eventCalculator is not null && calculatorGeneration == generation ? consumedEvents : 0;
        var suffix = new TraceEvent[evidenceCount - after];
        events.CopyTo(after, suffix, 0, suffix.Length);
        return new(new(generation, evidenceRevision, after, suffix), observer);
    }

    private EvidenceObject? CalculateEvents(EventRequest request, CancellationToken token)
    {
        var batch = request.Batch;
        if (eventCalculator is null || calculatorGeneration != batch.Generation)
        {
            eventCalculator = eventCalculatorFactory!();
            calculatorGeneration = batch.Generation; consumedEvents = 0;
        }
        try
        {
            var result = eventCalculator(batch, request.Observer, options.Summary, token);
            consumedEvents = batch.AfterEvidenceIndex + batch.Events.Count;
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            eventCalculator = null; consumedEvents = 0; throw;
        }
        catch
        {
            eventCalculator = null; consumedEvents = 0;
            // Replay is reserved for calculation failure. Capture exactly this request's prefix, not later arrivals.
            TraceEvent[] replay;
            lock (gate)
            {
                if (generation != batch.Generation || disposed) throw;
                replay = new TraceEvent[batch.AfterEvidenceIndex + batch.Events.Count];
                events.CopyTo(0, replay, 0, replay.Length);
            }
            var fallback = eventCalculatorFactory!();
            var result = fallback(batch with { AfterEvidenceIndex = 0, Events = replay }, request.Observer, options.Summary, token);
            eventCalculator = fallback; calculatorGeneration = batch.Generation; consumedEvents = replay.Length;
            return result;
        }
    }

    // The streams detach one business event before offering it to their independent sessions.
    // Core recognizes parser-owned containers too; arbitrary read-only wrappers still require a copy.
    internal static TraceEvent CaptureEvent(TraceEvent item) => TraceEventSnapshot.Capture(item);
}
