using EndfieldLogs.Core.Events;
using System.Numerics;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;
using static EndfieldLogs.Runtime.Tracing.TraceData;

namespace EndfieldLogs.Runtime.Events;

// One sequence per capture, independent of recording start, stop or volume rotation.
internal sealed partial class BattleEventBuilder
{
    private long sequence;
    private static EvidenceObject OperationSource(EvidenceObject origin, int? detailIndex)
    {
        Dictionary<string, EvidenceValue> source = [];
        if (origin.Get("session_id") is EvidenceText { Value.Length: > 0 } session) source["session_id"] = session;
        if (origin.Get("seq_id") is EvidenceInteger seq) source["operation_seq"] = seq;
        if (detailIndex is int index)
            source["detail_index"] = index == 0 && origin.Get("context_detail_index") is EvidenceInteger original
                && original.Value >= 0 && original.Value <= int.MaxValue ? original : new EvidenceInteger(index);
        if (origin.Get("generation") is EvidenceInteger generation && generation.Value >= 0 && generation.Value < BigInteger.One << 32) source["generation"] = generation;
        if (DecimalRange(origin.Get("operation_owner_id"), 0, BigInteger.One << 64)) source["owner_id"] = EventFields.Normalize(origin.Get("operation_owner_id"), identity: true);
        return new(source);
    }

    private BattleEvent Build(long ts, string type, EvidenceObject data, EvidenceObject origin, int? detailIndex = null)
    {
        var source = OperationSource(origin, detailIndex);
        var tickValue = origin.Get("client_tick_tms") is EvidenceInteger rawTick && rawTick.Value >= long.MinValue && rawTick.Value <= long.MaxValue ? (long?)rawTick.Value : null;
        if (type is "loadout_slot" or "loadout_stats") data = TraceLoadout.Native(data);
        var fields = EventFields.Prepare(data);
        return new(++sequence, ts, type, (EvidenceObject)EvidenceJson.TakeReadOnlyOwnership(fields),
            (EvidenceObject)EvidenceJson.TakeReadOnlyOwnership(source), tickValue);
    }

    private void EmitStructured(long ts, string type, EvidenceObject data, EvidenceObject origin)
    {
        FlushStarts();
        AppendStructured(ts, type, data, origin);
    }

    private void AppendStructured(long ts, string type, EvidenceObject data, EvidenceObject origin, int? detailIndex = null)
        => eventOutput!(Build(ts, type, data, origin, detailIndex));
}
