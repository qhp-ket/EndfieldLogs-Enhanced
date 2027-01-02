using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Runtime.Overlays;

// Resolve static data once when a countdown is requested. Protocol ids never become resource paths.
internal static class TimedBuffNames
{
    public static (IReadOnlyDictionary<string, string> Labels, Dictionary<string, string> Gear) Load(ResourceFiles files)
    {
        var gear = ItemEffectCatalog.SuitNames(files);
        foreach (var (id, weapon) in new WeaponCatalog(files).Entries)
            if (weapon.Get("weapon_name") is EvidenceText { Value: { Length: > 0 } name } && name != id)
                gear["buff_" + id] = name;
        return (BuffDisplay.Names(files), gear);
    }

    public static string? Equipment(string code, Dictionary<string, string>? gear) => ItemEffectCatalog.Find(code, gear);

    internal static string? Attachment(string code) => EndfieldLogs.Core.Ingestion.AttachmentTemplate.Element(code) switch
    {
        "physical" => "破防",
        "pulse" => "电磁附着",
        "fire" => "灼热附着",
        "cryst" => "寒冷附着",
        "natural" => "自然附着",
        _ => null,
    };

    // Match the actual debuff, including reactions with a different attachment element.
    internal static (string Key, string Name)? Anomaly(string code) => code switch
    {
        "buff_physical_do_fracture" => ("fracture", "碎甲"),
        "buff_common_pulse_pulse_conduct_triggered_do" or "buff_common_pulse_triggered" or
        "buff_common_pulse_fire_triggered" or "buff_common_pulse_cryst_triggered" or
        "buff_common_pulse_natural_triggered" => ("conduct", "导电"),
        "buff_common_natural_triggered" or "buff_common_natural_natural_corrupt_do" or "buff_common_natural_fire_triggered" or
        "buff_common_natural_cryst_triggered" or "buff_common_natural_pulse_triggered" => ("corrosion", "腐蚀"),
        "buff_common_fire_triggered" or "buff_common_fire_fire_burning_triggered" or
        "buff_common_fire_cryst_triggered" or "buff_common_fire_pulse_triggered" or
        "buff_common_fire_natural_triggered" => ("burning", "燃烧"),
        "buff_common_cryst_triggered" or "buff_common_cryst_cryst_frozen_triggered_do" or
        "buff_common_cryst_fire_triggered" or "buff_common_cryst_pulse_triggered" or
        "buff_common_cryst_natural_triggered" or "buff_common_cryst_cryst_triggered_infinity_lv008" or
        "buff_common_cryst_cryst_triggered_infinity_rdg003" or "buff_common_cryst_cryst_triggered_infinity_train" => ("frozen", "冻结"),
        _ => null,
    };

    // Shared against that target, still subject to the effect's damage-type conditions.
    // An attachment, control effect or personal trigger on an enemy is not sufficient.
    public static bool AmplifiesIncomingDamage(string code, string? tags)
    {
        if (Anomaly(code)?.Key is "fracture" or "conduct" or "corrosion" || code.StartsWith("buff_common_affixes_vulnerable_", StringComparison.Ordinal) ||
            code is "buff_wpn_funnel_0016_will_atk" or "buff_chr_0031_mifu_vulnerablephysic_comboskill" or
                "buff_chr_0039_mimino_ultimate_skill_vulnerable_physical_kid") return true;
        return tags?.Split('/', StringSplitOptions.TrimEntries).Any(tag =>
            tag is "脆弱" or "物理脆弱" or "易伤" or "承伤易伤" or "减抗" or "碎甲" or "导电" or "腐蚀") == true;
    }

    public static string? Known(string key) => SkillDisplayNames.ResistanceIgnore(key)?.Name ?? key switch
    {
        "buff_equipsuit_critsuitatk_01" => "攻击提升",
        "buff_equipsuit_cpinflict_01_elecdamageadd" => "电磁增伤",
        "buff_equipsuit_cpinflict_01_crystdamageadd" => "寒冷增伤",
        "buff_equipsuit_fninflict_01_firedamageadd" => "灼热增伤",
        "buff_equipsuit_fninflict_01_poisedamageadd" => "自然增伤",
        "buff_equipsuit_combosuit_01_adddamage" => "全队增伤",
        "buff_wpn_funnel_0016_will_atk" => "法术易伤",
        "buff_chr_0031_mifu_vulnerablephysic_comboskill" or
        "buff_chr_0039_mimino_ultimate_skill_vulnerable_physical_kid" => "物理脆弱",
        "buff_common_affixes_vulnerable_physical" => "物理脆弱",
        "buff_common_affixes_vulnerable_spell" => "法术脆弱",
        "buff_chr_0037_minghe_thundertrigger" => "殷雷",
        "buff_common_affixes_vulnerable_crystal" => "寒冷脆弱",
        "buff_common_affixes_vulnerable_fire" => "灼热脆弱",
        "buff_common_affixes_vulnerable_natural" => "自然脆弱",
        "buff_common_affixes_vulnerable_pulse" => "电磁脆弱",
        "buff_common_affixes_enhance_fire" or "buff_common_affixes_enhance_fire_default_child" => "灼热增幅",
        "buff_common_affixes_enhance_crystal" or "buff_common_affixes_enhance_crystal_default_child" => "寒冷增幅",
        "buff_common_affixes_enhance_pulse" or "buff_common_affixes_enhance_pulse_default_child" => "电磁增幅",
        "buff_common_affixes_enhance_natural" or "buff_common_affixes_enhance_natural_default_child" => "自然增幅",
        _ => Attachment(key) ?? Anomaly(key)?.Name,
    };
}
