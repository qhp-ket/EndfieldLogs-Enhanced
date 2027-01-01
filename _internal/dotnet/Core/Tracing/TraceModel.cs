using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Events;

namespace EndfieldLogs.Core.Tracing;

public static class TraceModel
{
    internal static HashSet<string> Identities => EventFields.Identities;
    internal static HashSet<string> OpaqueFields => EventFields.OpaqueFields;
    public static EvidenceValue Normalize(EvidenceValue value, bool identity = false) => EventFields.Normalize(value, identity);

    public static TraceEvent Encode(BattleEvent item) => item as TraceEvent ?? new(item.Sequence, item.CapturedAtMs,
        item.Type, CompactPrepared(item.Data, item.Source, item.ClientTickMs, item.Type), item.Source, item.ClientTickMs);

    public static EvidenceObject Compact(EvidenceObject input, EvidenceObject source, long? tick, string? type = null)
        => CompactPrepared(EventFields.Prepare(input), source, tick, type);

    private static EvidenceObject CompactPrepared(EvidenceObject data, EvidenceObject source, long? tick, string? type)
    {
        var fields = data.Fields.ToDictionary();
        var context = source.Fields.ToDictionary();
        if (tick is long time) context["client_tick_ms"] = new EvidenceInteger(time);
        foreach (var row in new[] { fields, fields.GetValueOrDefault("observation") is EvidenceObject observation ? observation.Fields.ToDictionary() : null })
        {
            if (row is null) continue;
            foreach (var (key, common) in ReferenceEquals(row, fields) ? EventContext.RootContext : EventContext.Observation(type))
                if (row.TryGetValue(key, out var child) && context.TryGetValue(common, out var shared)
                    && child.GetType() == shared.GetType() && EvidenceJson.PythonEquals(child, shared)) row.Remove(key);
            if (!ReferenceEquals(row, fields)) fields["observation"] = new EvidenceObject(row);
        }
        if (fields.GetValueOrDefault("evidence") is EvidenceObject evidence && evidence.Get("packet_context") is EvidenceObject { Fields.Count: 2 } packet
            && EvidenceJson.PythonEquals(packet.Get("packetSeq"), source.Get("operation_seq"))
            && EvidenceJson.PythonEquals(packet.Get("packetSessionId"), source.Get("session_id")))
            fields["evidence"] = new EvidenceObject(evidence.Fields.Where(pair => pair.Key != "packet_context").ToDictionary());
        return new(fields);
    }
    public static EvidenceObject Data(BattleEvent item) => item.ReadFields();
}
