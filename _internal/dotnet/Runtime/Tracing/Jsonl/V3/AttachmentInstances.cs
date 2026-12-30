using System.Numerics;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Runtime.Tracing.TraceData;

namespace EndfieldLogs.Runtime.Tracing;

// The placeholder is shared across effects and targets. Never use it as a storage
// key. One real UID anchors a refreshable group until replacement or removal.
internal sealed class AttachmentInstances
{
    internal sealed class Group(BigInteger uid, BigInteger target, string code)
    {
        internal readonly BigInteger Uid = uid;
        internal readonly BigInteger Target = target;
        internal readonly string Code = code;
        internal int Count = 1;
    }

    private readonly Dictionary<BigInteger, Group> instances = [];
    private readonly Dictionary<(BigInteger, string), Group> targets = [];

    internal void Clear() { instances.Clear(); targets.Clear(); }
    internal BigInteger? Bound(BigInteger target, string code) => targets.GetValueOrDefault((target, code))?.Uid;

    internal Group? Apply(BigInteger uid, BigInteger? target, string code)
    {
        if (target is not { Sign: > 0 } id || AttachmentTemplate.Element(code) == null) return null;
        var key = (id, code);
        if (uid == uint.MaxValue)
        {
            if (!targets.TryGetValue(key, out var active)) return null;
            active.Count = Math.Min(active.Count + 1, AttachmentTemplate.Capacity);
            return active;
        }
        if (targets.TryGetValue(key, out var prior))
        {
            if (prior.Uid == uid) return prior;
            instances.Remove(prior.Uid);
        }
        if (instances.Remove(uid, out var previous)) targets.Remove((previous.Target, previous.Code));
        return targets[key] = instances[uid] = new(uid, id, code);
    }

    internal static BigInteger? Reduction(EvidenceObject? op)
    {
        if (op == null || op.Get("force") is EvidenceBoolean { Value: true }) return null;
        if (op.Get("reduce_layer") is EvidenceInteger direct) return direct.Value;
        return op.Get("action") is EvidenceObject action && action.Get("finish_buff_action") is EvidenceObject finish
            ? Int(finish.Get("finish_layer_cnt")) : null;
    }

    // A positive reduction proves survival only if more layers were actually observed.
    internal Group? Finish(BigInteger uid, EvidenceObject? op, EvidenceObject? detail)
    {
        if (!instances.TryGetValue(uid, out var group)) return null;
        if (Reduction(op) is { Sign: > 0 } amount && amount < group.Count &&
            (detail == null || Id(detail.Get("target_id")) is not { } target || target == group.Target))
        {
            group.Count -= (int)amount;
            return group;
        }
        instances.Remove(uid);
        targets.Remove((group.Target, group.Code));
        return null;
    }
}
