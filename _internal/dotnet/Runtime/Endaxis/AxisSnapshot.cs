using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;
using static EndfieldLogs.Runtime.Endaxis.EndaxisExport;

namespace EndfieldLogs.Runtime.Endaxis;

/// <summary>将已完成贡献分配的模拟结果投影为公共分析快照并核对守恒。</summary>
internal static class AxisSnapshot
{
    internal static EvidenceObject Read(string json) => Build((EvidenceObject)EvidenceJson.Parse(json));

    internal static EvidenceObject Build(EvidenceObject snapshot)
    {
        var fields = snapshot.Fields.ToDictionary();
        var names = Rows(snapshot.Get("participants")).ToDictionary(p => Text(p, "character_key"),
            p => TimelineSkills.CharacterName(Text(p, "character_key"), Text(p, "character_name")));
        EvidenceObject Named(EvidenceObject row, string prefix = "")
        {
            var values = row.Fields.ToDictionary();
            if (names.TryGetValue(Text(row, prefix + "character_key"), out var name))
                values[prefix + "character_name"] = new EvidenceText(name);
            return new(values);
        }
        fields["participants"] = new EvidenceArray(Rows(snapshot.Get("participants")).Select(p => Named(p)).ToArray());
        var events = Rows(snapshot.Get("timeline_events")).Select(row =>
        {
            var values = Named(Named(row, "source_"), "target_").Fields.ToDictionary();
            if (Text(row, "event_type") == "damage")
            {
                values["event_name"] = new EvidenceText(TimelineSkills.Label(Text(row, "event_key")).Name);
                values["rdps_contributions"] = new EvidenceArray(Rows(row.Get("rdps_contributions")).Select(c => Named(c)).ToArray());
            }
            return new EvidenceObject(values);
        }).ToArray();
        fields["timeline_events"] = new EvidenceArray(events);
        var summary = BattleEvidence.Summary(events);
        var total = Number(snapshot.Get("battle") as EvidenceObject, "total_damage") ?? double.NaN;
        var tolerance = Math.Max(1, total) * 1e-7;
        if (!double.IsFinite(total) || summary.Covered != summary.Hits || Math.Abs(summary.Damage - total) > tolerance ||
            Math.Abs(summary.Allocated - total) > tolerance) throw new InvalidDataException("Endaxis 伤害或贡献核对失败");
        var stats = events.Where(e => Text(e, "event_type") == "damage")
            .GroupBy(e => (Owner: Text(e, "source_character_key"), Skill: Text(e, "event_key")))
            .Select(g =>
            {
                var count = g.Select(e => Text(e, "axis_cast_id")).Where(id => id.Length > 0).Distinct().Count();
                var damage = g.Sum(e => Number(e, "value") ?? 0);
                return SettingsData.Make(("character_key", g.Key.Owner), ("character_name", names[g.Key.Owner]),
                    ("skill_key", g.Key.Skill), ("cast_count", count), ("total_damage", damage),
                    ("max_damage", g.Max(e => Number(e, "value"))), ("avg_damage", count > 0 ? damage / count : null));
            });
        fields["role_skill_stats"] = new EvidenceArray(stats.ToArray());
        return new(fields);
    }
}
