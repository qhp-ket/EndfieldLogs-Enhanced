using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Runtime.Endaxis;

internal sealed record AxisExportInput(double Duration, AxisExportActor[] Team, AxisExportCast[] Casts, AxisExportControl[] Controls);
internal sealed record AxisExportActor(string Key, int? Slot, int? Level, int? Potential, string Weapon, int? Refine, string[] Gears);
internal sealed record AxisExportCast(string Owner, string Skill, double Ms);
internal sealed record AxisExportControl(string Owner, double Ms);

internal static class EndaxisExport
{
    // 仅传递建轴需要的白名单字段。禁止将原始日志、设备或玩家标识传入工程。
    internal static AxisExportInput Input(EvidenceObject report)
    {
        var loadout = Rows(report.Get("loadout")).GroupBy(o => Text(o, "character_key"))
            .ToDictionary(g => g.Key, g => g.Last());
        var casts = (from row in Rows(report.Get("casts"))
                     let owner = Text(row, "character_key")
                     let skill = Text(row, "skill_key")
                     let ms = Number(row, "ts_ms_from_start")
                     where owner.StartsWith("chr_", StringComparison.Ordinal) && ms.HasValue && skill.Length > 0
                     orderby ms
                     select new AxisExportCast(owner, skill, ms.GetValueOrDefault())).ToArray();
        var keys = loadout.Keys.Concat(Rows(report.Get("participants")).Select(r => Text(r, "character_key")))
            .Concat(casts.Select(c => c.Owner)).Where(k => k.StartsWith("chr_", StringComparison.Ordinal)).Distinct();
        var team = keys.Select(key =>
        {
            var row = loadout.GetValueOrDefault(key);
            int? Integer(string field) => Number(row, field) is { } n && n == Math.Truncate(n) ? checked((int)n) : null;
            return new AxisExportActor(key, Integer("slot"), Integer("character_level"), Integer("potential"),
                Text(row, "weapon_template"), Integer("weapon_refine"),
                Rows(row?.Get("equips")).Select(g => Text(g, "item_id")).Where(id => id.Length > 0).ToArray());
        }).OrderBy(e => e.Slot ?? 99).ToArray();
        var controls = (from row in Rows(report.Get("atb_events"))
                        let owner = Text(row, "character_key")
                        let ms = Number(row, "ts_ms_from_start")
                        where ms.HasValue && owner.Length > 0
                        orderby ms
                        select new AxisExportControl(owner, ms.GetValueOrDefault())).ToArray();
        return new(Number(report.Get("battle") as EvidenceObject, "duration_ms") ?? 0, team, casts, controls);
    }

    internal static IEnumerable<EvidenceObject> Rows(EvidenceValue? value) =>
        value is EvidenceArray a ? a.Items.OfType<EvidenceObject>() : [];
    internal static string Text(EvidenceObject? row, string key) => (row?.Get(key) as EvidenceText)?.Value ?? "";
    internal static double? Number(EvidenceObject? row, string key) => row == null ? null : BattleEvidence.Number(row.Get(key));
}
