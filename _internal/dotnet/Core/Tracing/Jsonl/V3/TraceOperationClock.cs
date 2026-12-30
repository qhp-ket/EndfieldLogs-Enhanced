using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

/// <summary>
/// A CS_BATTLE_OP clock sample is a first-class event, even for an operation with
/// no other observations. Only its contiguous details can share its four fields.
/// References never chain, wait for another record or cross a volume boundary.
/// </summary>
internal sealed class TraceOperationClock
{
    private sealed record Sample(EvidenceInteger Seq, EvidenceInteger Session, EvidenceInteger Operation,
        EvidenceInteger Wall, EvidenceInteger Tick);
    private Sample? last;

    internal EvidenceObject Transform(EvidenceObject envelope, bool writing)
    {
        if (envelope.Get("source") is not EvidenceObject source)
            throw new InvalidDataException("Missing trace source");
        var sample = envelope.Get("type") is EvidenceText { Value: "clock_tick" };
        if (source.Fields.TryGetValue("clock_ref", out var reference))
        {
            if (writing || sample || last == null || !last.Seq.Equals(reference) ||
                source.Fields.ContainsKey("session_ref") || source.Fields.ContainsKey("session_id") ||
                source.Fields.ContainsKey("operation_seq") || envelope.Fields.ContainsKey("captured_at_ms") ||
                envelope.Fields.ContainsKey("client_tick_ms"))
                throw new InvalidDataException("Invalid or conflicting trace clock reference");
            var fields = source.Fields.ToDictionary();
            fields.Remove("clock_ref");
            fields["operation_seq"] = last.Operation;
            fields["session_ref"] = last.Session;
            var expanded = envelope.Fields.ToDictionary();
            expanded["captured_at_ms"] = last.Wall;
            expanded["client_tick_ms"] = last.Tick;
            expanded["source"] = new EvidenceObject(fields);
            return new(expanded);
        }
        if (sample)
        {
            last = envelope.Get("seq") is EvidenceInteger seq && envelope.Get("captured_at_ms") is EvidenceInteger wall &&
                source.Get("session_ref") is EvidenceInteger session && source.Get("operation_seq") is EvidenceInteger { Value.Sign: >= 0 } operation &&
                envelope.Get("data") is EvidenceObject data && data.Get("source") is EvidenceText { Value: "CS_BATTLE_OP" } &&
                data.Get("tick_ms") is EvidenceInteger { Value.Sign: > 0 } tick
                ? new(seq, session, operation, wall, tick) : null;
            return envelope;
        }
        if (!writing || last == null || !last.Session.Equals(source.Get("session_ref")) ||
            !last.Operation.Equals(source.Get("operation_seq")) || !last.Wall.Equals(envelope.Get("captured_at_ms")) ||
            !last.Tick.Equals(envelope.Get("client_tick_ms")))
        {
            last = null;
            return envelope;
        }
        var remainder = source.Fields.ToDictionary();
        remainder.Remove("operation_seq");
        remainder.Remove("session_ref");
        remainder["clock_ref"] = last.Seq;
        var compact = envelope.Fields.ToDictionary();
        compact.Remove("captured_at_ms");
        compact.Remove("client_tick_ms");
        compact["source"] = new EvidenceObject(remainder);
        return new(compact);
    }
}
