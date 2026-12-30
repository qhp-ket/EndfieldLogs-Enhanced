using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// The line is the immutable evidence identity. The operation orders actions,
// while the client tick measures game durations and groups same-tick effects.
internal readonly record struct ResourceStamp(int Line, int Session, long Operation, long Tick);

internal sealed class ResourceClockCapture
{
    private readonly List<ResourceStamp> stamps = [];
    private string session = "";
    private int segment = 1;
    private long lastOperation = -1, lastTick = -1, lastCapture, frame = -1;

    internal ResourceStamp[] Snapshot() => stamps.ToArray();
    internal void ObserveText(ResourceStamp stamp) => stamps.Add(stamp);

    private static long Read(EvidenceValue value) =>
        value is EvidenceInteger i && i.Value >= 0 && i.Value < long.MaxValue ? (long)i.Value : -1;

    internal bool Begin(TraceEvent item)
    {
        var id = Text(item.Source, "session_id");
        if (id.Length == 0 || id == session) return false;
        if (session.Length != 0) segment++;
        session = id;
        lastOperation = lastTick = frame = -1;
        return true;
    }

    internal void Observe(int line, TraceEvent item, bool signal, string? canonical)
    {
        var anchor = item.Type == "clock_tick" && Text(item.Data, "source") is "CS_BATTLE_OP" or "GAME_TIMER_TICK";
        if (!signal && !anchor && item.Type != "damage")
        {
            if (item.Type is not ("buff_start" or "buff_apply" or "buff_end")) return;
            var key = canonical ?? Text(item.Data, "template");
            if (key is not ("" or "unknown_buff") && !char.IsAsciiDigit(key[0]) && !Tracked(key)) return;
        }

        var operation = Read(item.Source.Get("operation_seq"));
        if (operation < 0) operation = Read(item.Data.Get("operation_seq"));
        var tick = item.ClientTickMs is >= 0 ? item.ClientTickMs.Value : Read(item.Data.Get(anchor ? "tick_ms" : "client_tick_ms"));
        if (anchor) frame = tick;
        if (tick >= 0)
        {
            if (tick != frame) frame = -1;
            lastOperation = operation;
            lastTick = tick;
            lastCapture = item.CapturedAtMs;
        }
        else if (operation >= 0 && operation == lastOperation) tick = lastTick;
        else if (frame >= 0) tick = frame;
        else if (operation >= 0 && stamps.Count > 0 && stamps[^1].Session == segment && stamps[^1].Operation == operation)
            tick = stamps[^1].Tick;
        else if (lastTick >= 0)
        {
            // Incomplete historical logs: keep the fallback on the game clock's scale.
            tick = Math.Max(0, lastTick + (item.CapturedAtMs - lastCapture));
        }
        else if (operation >= 0 || session.Length != 0)
        {
            // Old records without any clock use one fallback time per operation.
            tick = item.CapturedAtMs;
        }
        if (!anchor && (tick >= 0 || operation >= 0 || session.Length != 0))
            stamps.Add(new(line, segment, operation, tick));
    }
}

internal readonly struct ResourceClock
{
    private readonly Dictionary<int, (int Order, int Session, long Tick)>? byLine;

    internal ResourceClock(IReadOnlyList<ResourceStamp>? stamps)
    {
        if (stamps is not { Count: > 0 }) return;
        byLine = new(stamps.Count);
        // In-order ingestion is the fast path. Reassign only the ordering slots
        // of a disordered run, never its evidence IDs or its neighbours' sessions.
        for (var start = 0; start < stamps.Count;)
        {
            var end = start + 1;
            var sorted = true;
            var byOperation = stamps[start].Operation >= 0;
            while (end < stamps.Count && stamps[end].Session == stamps[start].Session &&
                   (stamps[end].Operation >= 0) == byOperation)
            {
                if (byOperation ? stamps[end].Operation < stamps[end - 1].Operation :
                    stamps[end].Tick >= 0 && stamps[end].Tick < stamps[end - 1].Tick) sorted = false;
                end++;
            }
            var ordered = sorted ? null : Enumerable.Range(start, end - start).Select(i => stamps[i])
                .OrderBy(s => byOperation ? s.Operation : s.Tick).ToArray();
            for (var i = start; i < end; i++)
            {
                var stamp = ordered == null ? stamps[i] : ordered[i - start];
                byLine[stamp.Line] = (stamps[i].Line, stamp.Session, stamp.Tick);
            }
            start = end;
        }
    }

    internal int Order(double line) => byLine?.TryGetValue((int)line, out var stamp) == true ? stamp.Order : (int)line;
    internal int Session(double line) => byLine?.TryGetValue((int)line, out var stamp) == true ? stamp.Session : 0;

    // Zero denotes a missing end throughout the ledger. Tick zero is valid.
    private double At(EvidenceObject row, string lineKey, string timeKey) =>
        byLine?.TryGetValue((int)Number(row, lineKey), out var stamp) == true && stamp.Tick >= 0
            ? (double)stamp.Tick + 1 : Number(row, timeKey);
    internal double Time(EvidenceObject row) => At(row, "line_no", "ts_ms");
    internal double End(EvidenceObject row) => row.Get("end_is_observation_boundary") is EvidenceBoolean { Value: true }
        ? 0 : At(row, "end_line_no", "end_ts_ms");

    internal bool During(EvidenceObject marker, EvidenceObject action)
    {
        var at = (Time(action), Order(Number(action, "line_no")));
        if (at.CompareTo((Time(marker), Order(Number(marker, "line_no")))) < 0) return false;
        var end = End(marker);
        if (end > 0 && at.CompareTo((end, Order(Number(marker, "end_line_no")))) >= 0) return false;
        var snapshot = At(marker, "snapshot_end_line_no", "snapshot_end_ts_ms");
        return snapshot <= 0 || at.CompareTo((snapshot, Order(Number(marker, "snapshot_end_line_no")))) < 0;
    }
}
