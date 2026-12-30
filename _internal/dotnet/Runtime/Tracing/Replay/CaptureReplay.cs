using System.Numerics;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;

namespace EndfieldLogs.Runtime.Tracing;

/// <summary>
/// A new connection can begin by resending a suffix of the previous operation stream.
/// Only the analysis view skips a proved replay. Disk evidence and volume validation
/// stay complete, including both connection IDs and capture reset markers.
/// </summary>
internal static partial class CaptureReplay
{
    private const int Limit = 512;

    internal static IEnumerable<TraceEvent> Events(IEnumerable<TraceEvent> events) =>
        Unique(events.Select(item => new Frame(item.Data, item, 0))).Select(frame => frame.Event!);

    internal static IEnumerable<(int Line, EvidenceObject Row)> SessionRows(IEnumerable<string> lines, CancellationToken token)
    {
        IEnumerable<Frame> Frames()
        {
            var index = -1;
            foreach (var line in lines)
            {
                token.ThrowIfCancellationRequested(); index++;
                EvidenceValue value;
                try { value = EvidenceJson.Parse(line); }
                catch (FormatException) { continue; }
                if (value is not EvidenceObject row) throw new InvalidDataException("日志事件应为对象");
                yield return new(row, null, index);
            }
        }
        foreach (var frame in Unique(Frames())) yield return (frame.Line, frame.Data);
    }

    private readonly record struct Frame(EvidenceObject Data, TraceEvent? Event, int Line)
    {
        private EvidenceObject Source => Event?.Source ?? Data;
        internal string? Session => (Source.Get("session_id") as EvidenceText)?.Value;
        internal BigInteger? Operation => (Source.Get(Event == null ? "seq_id" : "operation_seq") as EvidenceInteger)?.Value;
        internal bool CaptureBoundary => Event?.Type switch
        {
            "battle_timer" => Data.Get("phase") is EvidenceText { Value: "reset" } &&
                Data.Get("source") is EvidenceText { Value: "CAPTURE_SESSION_START" },
            "official_timer" or "battle_timer_missing" => Data.Get("boundary") is EvidenceText { Value: "CAPTURE_SESSION_LOST" },
            _ => false,
        };
    }

    private static IEnumerable<Frame> Unique(IEnumerable<Frame> rows)
    {
        Queue<Frame> previous = new();
        List<Frame> boundaries = [];
        List<Frame>? replay = null;
        BigInteger? last = null;
        string? session = null;
        Continuation? continuation = null;
        CastBindings? casts = null;
        Frame? unresolvedCast = null;
        foreach (var row in rows)
        {
            if (unresolvedCast is { } cast)
            {
                yield return casts!.WithAction(cast, row);
                unresolvedCast = null;
            }
            var id = row.Session;
            if (replay != null)
            {
                // Wait for the first new operation to close all details of the last one.
                if (replay.Count < Limit && id == session && row.Operation is { } seq && seq <= last)
                {
                    replay.Add(row);
                    continue;
                }
                if (id != session || row.Operation != last + 1 || !Matches(previous, replay, row))
                {
                    casts = null;
                    foreach (var marker in boundaries) yield return marker;
                    foreach (var saved in replay) yield return saved;
                }
                else if (row.Event != null)
                    continuation = new Continuation(previous, replay);
                boundaries.Clear(); previous.Clear(); replay = null;
            }
            if (row.CaptureBoundary && boundaries.Count < 2)
            {
                boundaries.Add(row);
                continue;
            }
            if (!string.IsNullOrEmpty(id) && id != session)
            {
                continuation = null;
                session = id;
                if (previous.Count > 1 && row.Operation is { Sign: >= 0 } start && start < last)
                {
                    replay = [row];
                    continue;
                }
                casts = null;
                previous.Clear();
            }
            if (boundaries.Count > 0)
            {
                foreach (var marker in boundaries) yield return marker;
                continuation = null; casts = null; previous.Clear(); boundaries.Clear();
            }
            if (row.Event?.Type is "battle_reset" or "game_instance" or "squad" ||
                row.Event?.Type == "battle_timer" && row.Data.Get("phase") is EvidenceText { Value: "reset" })
            {
                continuation = null;
                casts = null;
            }
            if (row.Event?.Type == "official_timer" && row.Data.Get("phase") is EvidenceText { Value: "start" })
                casts = null;
            var observed = continuation?.Restore(row) ?? row;
            if (observed.Event?.Type == "skill_cast")
                observed = (casts ??= new()).Observe(observed, continuation != null);
            else if (casts != null && observed.Event?.Type is "entity_stats" or "entity_die" or "actor_mapping")
                casts.Entity(observed);
            if (string.IsNullOrEmpty(id) || row.Operation is not { } current) previous.Clear();
            else
            {
                if (previous.Count == Limit) previous.Dequeue();
                // An inherited cast label is not an independent observation on
                // this connection. A later rejoin must check the on-disk cast.
                previous.Enqueue(row.Event?.Type == "skill_cast" ? row : observed);
                last = current;
            }
            // A rejoined cast can lack a label before its first skill action.
            // Compare replays against the original observation, then enrich only
            // the analysis view. At most one row is deferred, never a live event.
            if (continuation != null && row.Event?.Type == "skill_cast" &&
                row.Data.Get("phase") is EvidenceText { Value: "start" } && row.Data.Get("skill") is EvidenceNull)
                unresolvedCast = observed;
            else yield return observed;
        }
        if (unresolvedCast is { } tail) yield return tail;
        foreach (var marker in boundaries) yield return marker;
        if (replay != null) foreach (var saved in replay) yield return saved;
    }
}
