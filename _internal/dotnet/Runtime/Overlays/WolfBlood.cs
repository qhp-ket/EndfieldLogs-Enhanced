using EndfieldLogs.Runtime.Events;
using System.Numerics;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Tracing;
using EndfieldLogs.Runtime.Vision;

namespace EndfieldLogs.Runtime.Overlays;

// 狼之绯每层各有一个无限时长的实例。满层后的效果另有 UID，只有它能开启倒计时。
internal sealed class WolfBlood
{
    private const string Layer = "buff_wpn_sword_0022_layer";
    private const string Full = "buff_wpn_sword_0022_final";
    private readonly Dictionary<BigInteger, BuffChange> instances = [];

    public void Clear() => instances.Clear();

    public bool Observe(BuffChange change)
    {
        if (instances.TryGetValue(change.Instance, out var old) && change.Timestamp < old.Timestamp) return true;
        instances.Remove(change.Instance);
        if (change.Template is not (Layer or Full)) return false;
        if (change.Values != null) instances[change.Instance] = change;
        return true;
    }

    public EvidenceArray Snapshot(long now, IReadOnlyList<VisionMember>? squad)
    {
        if (instances.Count == 0) return new([]);
        List<EvidenceValue> rows = [];
        foreach (var group in instances.Values.GroupBy(x => (x.TargetId, Key:
            ActorIdentity.CharacterKey(x.Target) ?? ActorIdentity.CharacterKey(x.Source))))
        {
            var (id, key) = group.Key;
            if (key == null) continue;
            var member = squad?.FirstOrDefault(x => x.CharacterKey == key);
            if (squad is { Count: > 0 } && (member == null ||
                member.BattleId is string battleId && id > 0 && battleId != TraceData.I(id.Value))) continue;
            int count = 0, maximum = 16;
            double duration = 0, remaining = 0;
            foreach (var effect in group)
            {
                var values = effect.Values!;
                if (effect.Template == Layer)
                {
                    count++;
                    if (values.TryGetValue("max_stack", out var cap) && cap is >= 1 and <= int.MaxValue &&
                        cap == Math.Truncate(cap)) maximum = (int)cap;
                }
                else if (values.TryGetValue("duration", out var seconds) && seconds is > 0 and <= 86400)
                {
                    var left = seconds - (now - effect.Timestamp) / 1000d;
                    if (left > remaining) { duration = seconds; remaining = Math.Min(left, seconds); }
                }
            }
            if (count == 0 && remaining <= 0) continue;
            rows.Add(TraceData.Make(("source", TimelineSkills.CharacterName(key)),
                ("count", Math.Min(maximum, count)), ("maximum", maximum),
                ("remaining", remaining), ("duration", duration)));
        }
        return new(rows);
    }
}
