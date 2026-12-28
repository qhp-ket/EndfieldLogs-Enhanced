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
    private sealed record Instance(long Start, long End, string Code, string Name, string Source, string Target, string? TargetKey, BigInteger? TargetId);
    private readonly Dictionary<BigInteger, Instance> active = [];
    private readonly List<BigInteger> expired = [];
    private const int MaxInstances = 512;
    public static BuffDurations Load(ResourceFiles files)
    {
        var (labels, equipment) = TimedBuffNames.Load(files);
        return new(new BuffRootCatalog(files).Roots, labels, equipment);
    }
    public void Clear() => active.Clear();

    public void Observe(BuffChange change)
    {
        var id = change.Instance;
        if (id <= 0 || id == uint.MaxValue || active.TryGetValue(id, out var previous) && change.Timestamp < previous.Start) return;
        active.Remove(id);
        var code = change.Template;
        if (change.Values is null || BuffDisplayClassification.IsNoise(code) ||
            !roots.TryGetValue(code, out var root) || root.Get("lifeType") is not EvidenceText { Value: "Limited" } ||
            root.Get("duration") is not EvidenceObject duration ||
            BuffLifetime.LimitedSeconds(duration, change.Values) is not double seconds || !double.IsFinite(seconds) ||
            seconds is < 1 or > 86400) return;
        var source = ActorIdentity.CharacterKey(change.Source);
        var target = ActorIdentity.CharacterKey(change.Target);
        if (source is null && target is null) return;
        var enemy = ActorIdentity.EnemyKey(change.Target) != null;
        var label = TimedBuffNames.Known(code) ?? names.GetValueOrDefault(code) ??
            BuffLabelCatalog.TimedLabel(code, source ?? "", enemy, change.Values.Keys);
        if (string.IsNullOrWhiteSpace(label)) return;
        if (label.Contains('/'))
            label = string.Join(" / ", label.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.Ordinal));
        if (TimedBuffNames.Equipment(code, gear) is { } equipment && !label.Contains(equipment, StringComparison.Ordinal))
            label = equipment + " · " + label;
        var end = change.Timestamp + (long)Math.Round(seconds * 1000);
        if (active.Count == MaxInstances)
        {
            var earliest = active.MinBy(row => row.Value.End);
            if (earliest.Value.End <= change.Timestamp) active.Remove(earliest.Key);
            else
            {
                var latest = active.MaxBy(row => row.Value.End);
                if (latest.Value.End <= end) return;
                active.Remove(latest.Key);
            }
        }
        active[id] = new(change.Timestamp, end, code, label,
            source == null ? "未知来源" : TimelineSkills.CharacterName(source),
            target == null ? (enemy ? "敌方" : "未知目标") : TimelineSkills.CharacterName(target), target, change.TargetId);
    }

    public EvidenceObject Snapshot(long now, IReadOnlyList<VisionMember>? squad = null, string? controlled = null)
    {
        expired.Clear();
        foreach (var (id, row) in active)
            if (row.End <= now) expired.Add(id);
        foreach (var id in expired) active.Remove(id);
        // A team effect can have one uid per target. Keep those lifetimes independent, group only for display.
        var visible = active.Values.OrderBy(item => item.End).ThenBy(item => item.Name, StringComparer.Ordinal)
            .DistinctBy(item => (item.Code, item.Source, item.Target, item.TargetId)).ToArray();
        var rows = Rows(visible, now);
        var party = squad?.Where(m => m.CharacterKey.Length != 0).Select(m => m.CharacterKey)
            .ToHashSet(StringComparer.Ordinal);
        // Insist on actual, simultaneous coverage by the same effect from the same source.
        // A single-target buff, enemy debuff or unknown teammate must not certify a party effect.
        EvidenceObject[] team = [], front = [];
        if (party is { Count: > 0 } && visible.Length > 0)
        {
            var allies = visible.Where(item => item.TargetKey != null && party.Contains(item.TargetKey)).ToArray();
            if (party.Count >= 2 && party.Count == squad!.Count)
            {
                var combined = allies.GroupBy(item => (item.Code, item.Source))
                    .Where(g => g.Select(x => x.TargetKey).Distinct().Count() == party.Count)
                    .Select(g => g.Key).ToHashSet();
                team = Rows(allies.Where(x => combined.Contains((x.Code, x.Source))), now);
            }
            if (controlled != null) front = Rows(allies.Where(x => x.TargetKey == controlled), now);
        }
        return TraceData.Make(("rows", rows), ("team_rows", team), ("active_rows", front),
            ("controlled", controlled), ("party_size", party?.Count ?? 0),
            ("status", rows.Length > 0 ? "监控中" : "暂无计时效果"));
    }

    // Apply each audience before the row limit so a busy fight cannot crowd out the selected operator.
    private static EvidenceObject[] Rows(IEnumerable<Instance> sorted, long now) =>
        sorted.GroupBy(item => (item.Source, item.Name, Remaining: Math.Ceiling((item.End - now) / 100d) / 10,
                Duration: (item.End - item.Start) / 1000d))
            .Take(12).Select(group =>
            {
                var item = group.Key;
                var targets = string.Join("、", group.Select(x => x.Target).Distinct(StringComparer.Ordinal));
                var codes = string.Join("\n", group.Select(x => x.Code).Distinct(StringComparer.Ordinal));
                return TraceData.Make(("name", item.Name), ("source", item.Source), ("target", targets),
                    ("code", codes), ("remaining", item.Remaining), ("duration", item.Duration));
            }).ToArray();
}
