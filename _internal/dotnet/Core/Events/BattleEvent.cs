using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Events;

// Sequence identifies a business observation, independently of the file sequence.
// Replays and capture share typed accessors. Dynamic payloads retain presence and unknown fields.
public record BattleEvent(long Sequence, long CapturedAtMs, string Type, EvidenceObject Data,
    EvidenceObject Source, long? ClientTickMs = null)
{
    public EventSource Operation => EventSource.Read(Source);
    public string? Phase => (Data.Get("phase") as EvidenceText)?.Value;
    public BuffGrant Grant => BuffGrant.Read(Data);
    public bool IsDamage => Type == "damage";

    internal virtual EvidenceObject ReadFields() => EventContext.Expand(this);

    public BattleEvent Capture()
    {
        var data = (EvidenceObject)FrozenEvidence.Capture(Data);
        var source = (EvidenceObject)FrozenEvidence.Capture(Source);
        return ReferenceEquals(data, Data) && ReferenceEquals(source, Source) ? this : this with { Data = data, Source = source };
    }
}

public readonly record struct EventSource(string Session, long? Sequence, uint? Generation, int? DetailIndex)
{
    internal static EventSource Read(EvidenceObject fields)
    {
        static long? Integer(EvidenceValue value, long max) =>
            value is EvidenceInteger i && i.Value >= 0 && i.Value <= max ? (long)i.Value : null;
        return new((fields.Get("session_id") as EvidenceText)?.Value ?? "",
            Integer(fields.Get("operation_seq"), long.MaxValue - 1), (uint?)Integer(fields.Get("generation"), uint.MaxValue),
            (int?)Integer(fields.Get("detail_index"), int.MaxValue));
    }
}

public readonly record struct BuffGrant(string? Actor, string? Target, string? Template, string? Instance, bool StartsInstance)
{
    internal static BuffGrant Read(EvidenceObject data) =>
        new((data.Get("source_actor_id") as EvidenceText)?.Value, (data.Get("target_id") as EvidenceText)?.Value,
            (data.Get("template") as EvidenceText)?.Value, (data.Get("buff_inst_id") as EvidenceText)?.Value,
            data.Get("buff_seq") is EvidenceInteger);
}
