using System.Text.Json;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;
using static EndfieldLogs.Runtime.Endaxis.EndaxisExport;

namespace EndfieldLogs.Runtime.Endaxis;

internal sealed record AxisImpact(int Frame, string Element, double[] Scale, double[] Poise, string Status, bool Projectile);
internal sealed record AxisSkill(string Group, int Duration, double Cost, bool Indirect, int Stop, double[] Recovery, AxisImpact[] Hits)
{
    internal string Action => Group switch
    {
        "enhancedBasicAttack" => "basicAttack",
        "enhancedBattleSkill" or "replacementBattleSkill" or "stanceTermination" => "battleSkill",
        "enhancedComboSkill" or "floatingComboSkill" => "comboSkill",
        _ => Group
    };

    internal string Category => Action switch
    {
        "battleSkill" => "战技", "comboSkill" => "连携", "ultimate" => "大招",
        "basicAttack" => "普攻", "finisher" => "处决", "plungingAttack" => "下落攻击", _ => "其他"
    };
}

internal sealed record AxisOperator(string Slug, string Key, int Weapon, int Main, int Sub,
    Dictionary<int, int[]> Panel, Dictionary<string, AxisSkill> Skills);

internal sealed class AxisRules(ResourceFiles resources)
{
    private static readonly Lazy<AxisOperator[]> Operators = new(() =>
    {
        using var stream = typeof(AxisRules).Assembly.GetManifestResourceStream("EndfieldLogs.AxisRules.json")!;
        return JsonSerializer.Deserialize<AxisOperator[]>(stream)!;
    });
    internal static AxisOperator? BySlug(string slug) => Operators.Value.FirstOrDefault(o => o.Slug == slug);
    internal static AxisOperator? ByKey(string key) => Operators.Value.FirstOrDefault(o => o.Key == Normalize(key));
    internal static string Normalize(string id) => id.Replace("chr_0002_endminm", "chr_0003_endminf", StringComparison.Ordinal);
    // Only freshly exported scenarios use stage defaults. Imported projects own their resource rules.
    private readonly Lazy<EvidenceObject> energy = new(() => EnergyObservations.Rules(resources));
    internal (double Capacity, double Initial, double Recovery, double Finisher) ExportEnergy(EvidenceObject report)
    {
        var (stage, capacity) = EnergyObservations.StageRules(report, energy.Value);
        var initial = Number(stage, "initial_value") ?? 200;
        var recovery = Number(stage, "base_recovery_per_second")
            ?? (Number(energy.Value, "base_recovery_per_second") ?? 8) * (Number(stage, "recovery_multiplier") ?? 1);
        return (capacity, Math.Clamp(initial, 0, capacity), recovery, Number(stage, "finisher_recovery") ?? 100);
    }

    private readonly Lazy<Dictionary<string, EvidenceObject>> gear = new(() =>
        Rows((resources.ReadRelative("data/local_tables/equip/pieces.json") as EvidenceObject)?.Get("entries"))
            .ToDictionary(r => Text(r, "itemId")));
    internal EvidenceObject? Suit(string id) => resources.ReadRelative($"data/local_tables/equip/items/{id}.json") as EvidenceObject;
    internal EvidenceObject? Gear(string id) => gear.Value.GetValueOrDefault(id);
    internal EvidenceObject? Weapon(string id, AxisOperator actor)
    {
        if (!id.StartsWith("wpn_", StringComparison.Ordinal) || id.Length > 80 ||
            !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return null;
        var weapon = resources.ReadRelative($"data/akedata/weapon/items/{id}.json") as EvidenceObject;
        return Number(weapon, "weapontype") == actor.Weapon ? weapon : null;
    }
}
