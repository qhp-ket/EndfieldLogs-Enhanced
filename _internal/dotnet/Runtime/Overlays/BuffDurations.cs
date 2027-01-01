using EndfieldLogs.Runtime.Events;
using System.Numerics;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Tracing;
using EndfieldLogs.Runtime.Vision;

namespace EndfieldLogs.Runtime.Overlays;

// An instance is ended by its matching uid, even if another operator has applied the same effect.
// Only explicitly time-limited effects with a meaningful player-facing label are eligible.
internal sealed class BuffDurations(IReadOnlyDictionary<string, EvidenceObject> roots,
    IReadOnlyDictionary<string, string> names, Dictionary<string, string>? gear = null)
{
    private sealed record Instance(long Start, long End, string Code, string Name, string Source, string? SourceKey, string Target,
        string? TargetKey, BigInteger? TargetId, int? Limit, int LayerCount, bool Enemy, bool EnemyBonus, bool EnemyAttachment);
    private readonly WolfBlood wolfBlood = new();
    private readonly EffectStackPolicy stacking = new(roots);
    private readonly Dictionary<BigInteger, Instance> active = [];
    private readonly List<BigInteger> expired = [];
    public static BuffDurations Load(ResourceFiles files)
    {
        var (labels, equipment) = TimedBuffNames.Load(files);
        return new(new BuffRootCatalog(files).Roots, labels, equipment);
    }
    public void Clear() { active.Clear(); wolfBlood.Clear(); }

    private (int? Timers, int LayerCount) StackLimits(string code, IReadOnlyDictionary<string, double> values, int applications)
    {
        if (stacking.Settings(code) is not { } settings ||
            settings.Get("stackingType") is not EvidenceText type || type.Value == "Unlimited") return (null, 0);
        var count = TraceData.Float(settings.Get("maxStackCnt"));
        if (settings.Get("useMaxStackCntKey") is EvidenceBoolean { Value: true } &&
            settings.Get("maxStackCntKey") is EvidenceText key && values.TryGetValue(key.Value, out var observed))
            count = observed;
        int? maximum = count is >= 1 and <= int.MaxValue && count == Math.Truncate(count.Value) ? (int)count : null;
        if (type.Value is "Stack" or "HighPriorityWithMaxStack") return (maximum, 0);
        // The same clock is refreshed for every application, including a refresh at the cap.
        return type.Value == "EnhanceAndRefresh" && maximum is int cap ? (1, Math.Min(applications, cap)) : (1, 0);
    }

    public void Observe(BuffChange change)
    {
        var id = change.Instance;
        if (id <= 0 || id == uint.MaxValue || active.TryGetValue(id, out var previous) && change.Timestamp < previous.Start) return;
        active.Remove(id);
        if (wolfBlood.Observe(change)) return;
        var code = change.Template;
        if (change.Values is null ||
            !roots.TryGetValue(code, out var root) || root.Get("lifeType") is not EvidenceText { Value: "Limited" } ||
            root.Get("duration") is not EvidenceObject duration ||
            BuffLifetime.LimitedSeconds(duration, change.Values) is not double seconds || !double.IsFinite(seconds) ||
            seconds is <= 0 or > 86400) return;
        var source = ActorIdentity.CharacterKey(change.Source);
        var target = ActorIdentity.CharacterKey(change.Target);
        var enemy = ActorIdentity.EnemyKey(change.Target) != null;
        if (!enemy && source is null && target is null) return;
        var label = TimedBuffNames.Known(code) ?? names.GetValueOrDefault(code);
        var tags = enemy || label == null ? BuffLabelCatalog.TimedLabel(code, source ?? "", enemy, change.Values.Keys) : null;
        label ??= tags;
        if (string.IsNullOrWhiteSpace(label)) return;
        if (label.Contains('/'))
            label = string.Join(" / ", label.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.Ordinal));
        if (TimedBuffNames.Equipment(code, gear) is { } equipment && !label.Contains(equipment, StringComparison.Ordinal))
            label = equipment + " · " + label;
        var end = change.Timestamp + (long)Math.Round(seconds * 1000);
        var (limit, layers) = StackLimits(code, change.Values, change.Applications);
        active[id] = new(change.Timestamp, end, code, label,
            source != null ? TimelineSkills.CharacterName(source) :
                ActorIdentity.EnemyKey(change.Source) != null ? "敌方" : "未知来源", source,
            target == null ? (enemy ? "敌方" : "未知目标") : TimelineSkills.CharacterName(target), target, change.TargetId,
            limit, layers, enemy, enemy && source != null && TimedBuffNames.AmplifiesIncomingDamage(code, tags),
            enemy && AttachmentTemplate.Element(code) != null);
    }

    public EvidenceObject Snapshot(long now, IReadOnlyList<VisionMember>? squad = null, string? controlled = null)
    {
        expired.Clear();
        foreach (var (id, row) in active)
            if (row.End <= now) expired.Add(id);
        foreach (var id in expired) active.Remove(id);

        string?[] slots = new string?[4];
        foreach (var member in squad ?? [])
            if (member.Slot is >= 0 and < 4) slots[member.Slot] = member.CharacterKey;

        // One entry per effective timer. Group numbers are local to this snapshot and reveal no actor IDs.
        List<EvidenceValue> rows = new(active.Count);
        int container = 0;
        foreach (var group in active.Values.GroupBy(x => (x.Code, x.Source, x.SourceKey, x.Target, x.TargetId)))
        {
            // A new application may arrive just before the replaced instance's end in the same tick.
            var maximum = group.First().Limit;
            var current = maximum is int limit && group.Count() > limit
                ? group.OrderByDescending(x => x.Start).Take(limit) : group;
            var stack = (maximum ?? group.Count()) > 1 ? ++container : 0;
            foreach (var effect in current)
                rows.Add(TraceData.Make(("name", effect.Name), ("source", effect.Source), ("target", effect.Target),
                    ("target_key", effect.TargetKey), ("code", effect.Code), ("stack_group", stack),
                    ("from_party", effect.SourceKey != null && (squad is not { Count: > 0 } ||
                        Array.IndexOf(slots, effect.SourceKey) >= 0)),
                    ("enemy", effect.Enemy), ("enemy_bonus", effect.EnemyBonus), ("enemy_attachment", effect.EnemyAttachment),
                    ("layer_count", effect.LayerCount), ("remaining", (effect.End - now) / 1000d),
                    ("duration", (effect.End - effect.Start) / 1000d)));
        }
        var wolf = wolfBlood.Snapshot(now, squad);
        return new(new Dictionary<string, EvidenceValue>
        {
            ["rows"] = new EvidenceArray(rows),
            ["wolf_blood"] = wolf,
            ["slots"] = TraceData.Value(slots),
            ["party"] = TraceData.Value(squad?.Select(x => x.CharacterKey) ?? []),
            ["controlled"] = TraceData.Value(controlled), ["party_size"] = new EvidenceInteger(squad?.Count ?? 0),
            ["status"] = new EvidenceText(rows.Count > 0 || wolf.Items.Count > 0 ? "监控中" : "暂无计时效果"),
        });
    }
}
