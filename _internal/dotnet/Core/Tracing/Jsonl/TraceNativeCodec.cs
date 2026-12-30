using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

/// <summary>V2 and V3 share session definitions and the immutable native event boundary.</summary>
internal abstract class TraceNativeCodec(TraceHeader header) : TraceVolumeCodec(header)
{
    private readonly List<string> sessionIds = [];
    private readonly Dictionary<string, int> sessionRefs = new(StringComparer.Ordinal);

    protected sealed override EvidenceObject? Decode(EvidenceObject row)
    {
        if (row.Get("type") is EvidenceText { Value: "definition" })
        {
            if (row.Get("kind") is EvidenceText { Value: "capture_session" }) DefineSession(row);
            else Define(row);
            return null;
        }

        var value = (EvidenceObject)FrozenEvidence.TakeOwnership(DecodeEvent(row));
        if (value.Get("data") is EvidenceObject data) CheckData(data);
        return value;
    }

    protected sealed override EvidenceObject Encode(EvidenceObject row, TraceEvent item, Action<EvidenceObject> emit)
    {
        CheckData(item.Data);
        if (item.Source.Get("session_id") is EvidenceText { Value.Length: > 0 } session)
        {
            if (!sessionRefs.TryGetValue(session.Value, out var reference))
            {
                reference = sessionRefs.Count + 1;
                emit(new EvidenceObject(new Dictionary<string, EvidenceValue>
                {
                    ["type"] = new EvidenceText("definition"), ["kind"] = new EvidenceText("capture_session"),
                    ["ref"] = new EvidenceInteger(reference), ["session_id"] = session,
                }));
                sessionRefs.Add(session.Value, reference);
            }
            row = Substitute(row, item.Source, "session_id", "session_ref", new EvidenceInteger(reference));
        }
        return EncodeEvent(row, emit);
    }

    private static void CheckData(EvidenceObject data)
    {
        if (data.Fields.ContainsKey("legacy_layout"))
            throw new InvalidDataException("Native events cannot contain legacy layouts");
    }

    private void DefineSession(EvidenceObject row)
    {
        if (row.Get("ref") is not EvidenceInteger reference || reference.Value != sessionIds.Count + 1
            || row.Get("session_id") is not EvidenceText { Value.Length: > 0 } session
            || !sessionRefs.TryAdd(session.Value, sessionIds.Count + 1))
            throw new InvalidDataException("Invalid or duplicate trace session definition");
        sessionIds.Add(session.Value);
    }

    protected EvidenceObject ExpandSession(EvidenceObject row)
    {
        if (row.Get("source") is not EvidenceObject source || !source.Fields.TryGetValue("session_ref", out var value))
            return row;
        if (value is not EvidenceInteger reference || reference.Value < 1 || reference.Value > sessionIds.Count
            || source.Fields.ContainsKey("session_id"))
            throw new InvalidDataException("Invalid trace session reference");
        return Substitute(row, source, "session_ref", "session_id", new EvidenceText(sessionIds[(int)reference.Value - 1]));
    }

    private static EvidenceObject Substitute(EvidenceObject row, EvidenceObject source, string from, string to, EvidenceValue value)
    {
        var fields = source.Fields.ToDictionary();
        fields.Remove(from);
        fields[to] = value;
        var envelope = row.Fields.ToDictionary();
        envelope["source"] = new EvidenceObject(fields);
        return new(envelope);
    }

    protected abstract void Define(EvidenceObject row);
    protected abstract EvidenceObject DecodeEvent(EvidenceObject row);
    protected abstract EvidenceObject EncodeEvent(EvidenceObject row, Action<EvidenceObject> emit);
}
