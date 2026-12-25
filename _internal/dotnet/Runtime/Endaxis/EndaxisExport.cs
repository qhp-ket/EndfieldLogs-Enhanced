using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Runtime.Endaxis;

internal static class EndaxisExport
{
    // 仅传递建轴需要的白名单字段。禁止将原始日志、设备或玩家标识传入工程。
    internal static object Input(EvidenceObject report)
    {
        var loadout = Rows(report.Get("loadout")).GroupBy(o => Text(o, "character_key"))
            .ToDictionary(g => g.Key, g => g.Last());
        var casts = Rows(report.Get("casts")).Select(c => new
        {
            owner = Text(c, "character_key"), skill = Text(c, "skill_key"), ms = Number(c, "ts_ms_from_start")
        }).Where(c => c.owner.StartsWith("chr_", StringComparison.Ordinal) && c.ms.HasValue && c.skill.Length > 0)
            .OrderBy(c => c.ms).ToArray();
        var keys = loadout.Keys.Concat(Rows(report.Get("participants")).Select(r => Text(r, "character_key")))
            .Concat(casts.Select(c => c.owner)).Where(k => k.StartsWith("chr_", StringComparison.Ordinal)).Distinct();
        var team = keys.Select(key =>
        {
            var row = loadout.GetValueOrDefault(key);
            return new
            {
                key, slot = Number(row, "slot"), level = Number(row, "character_level"), potential = Number(row, "potential"),
                weapon = Text(row, "weapon_template"), refine = Number(row, "weapon_refine"),
                gears = Rows(row?.Get("equips")).Select(g => Text(g, "item_id")).Where(id => id.Length > 0).ToArray()
            };
        }).OrderBy(e => e.slot ?? 99).ToArray();
        var controls = Rows(report.Get("atb_events")).Select(r => new
        {
            owner = Text(r, "character_key"), ms = Number(r, "ts_ms_from_start")
        }).Where(r => r.ms.HasValue && r.owner.Length > 0).OrderBy(r => r.ms).ToArray();
        return new { duration = Number(report.Get("battle") as EvidenceObject, "duration_ms") ?? 0, team, casts, controls };
    }

    internal static IEnumerable<EvidenceObject> Rows(EvidenceValue? value) =>
        value is EvidenceArray a ? a.Items.OfType<EvidenceObject>() : [];
    internal static string Text(EvidenceObject? row, string key) => (row?.Get(key) as EvidenceText)?.Value ?? "";
    internal static double? Number(EvidenceObject? row, string key) => row == null ? null : BattleEvidence.Number(row.Get(key));
}
