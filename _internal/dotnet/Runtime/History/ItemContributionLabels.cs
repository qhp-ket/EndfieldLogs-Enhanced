using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.History;

// Resolve against the credited operator's own loadout, even when someone else landed the hit.
internal sealed record ItemContributionLabels(string Template, string Weapon, string[] Affixes, string Suit)
{
    internal static ItemContributionLabels Find(EvidenceObject snapshot, string key)
    {
        static string Text(EvidenceObject? row, string name) => (row?.Get(name) as EvidenceText)?.Value ?? "";
        static IEnumerable<EvidenceObject> Rows(EvidenceObject? row, string name) =>
            row?.Get(name) is EvidenceArray array ? array.Items.OfType<EvidenceObject>() : [];
        var owner = Rows(snapshot, "loadout").FirstOrDefault(row => Text(row, "character_key") == key);
        var template = Text(owner, "weapon_template");
        var weapon = Text(owner, "weapon_name");
        if (template == "wpn_pistol_0013" && (weapon.Length == 0 || weapon == template)) weapon = "明日之星";
        var affixes = Rows(owner, "weapon_catalog_skilllist").Select(row => Text(row, "skillName")).ToArray();
        if (affixes.Length == 0) affixes = SupplementalNames(template);
        var sets = Rows(owner, "suit_effects").Where(row => row.Get("active") is EvidenceBoolean { Value: true })
            .Select(row => Text(row, "suit_name")).Distinct().ToArray();
        var suit = sets is [{ Length: > 0 } name] && !name.StartsWith("suit_", StringComparison.Ordinal) ? name : "未识别套装";
        return new(template, weapon.Length > 0 && !weapon.StartsWith("wpn_", StringComparison.Ordinal) ? weapon : "未识别武器",
            affixes, suit);
    }

    internal string Unresolved(ItemCategory category) => category switch
    {
        ItemCategory.Weapon => $"{Weapon} · 未细分",
        ItemCategory.Suit => $"套装效果 · {Suit} · 未细分",
        _ => "装备 · 未细分"
    };

    internal string Name(ItemTerm term, ItemEffectCatalog? catalog)
    {
        if (term.TriggerId is { } id && catalog != null)
        {
            if (term.Component == ItemComponent.SuitTrigger && catalog.Suit(id) is { } suit)
                return $"套装效果 · {suit} · {ItemEffectLabels.Describe(term, Template)}";
            if (term.Component == ItemComponent.WeaponTrigger &&
                (Template == "" || Affixes.Length < 3 || Weapon == "未识别武器" ||
                 !(id == "buff_" + Template || id.StartsWith("buff_" + Template + "_", StringComparison.Ordinal))) &&
                catalog.Weapon(id) is { } weapon)
            {
                var template = (weapon.Get("weapon_template") as EvidenceText)?.Value ?? "";
                var name = (weapon.Get("weapon_name") as EvidenceText)?.Value ?? Weapon;
                var third = weapon.Get("skilllist") is EvidenceArray list && list.Items.Count >= 3 &&
                    list.Items[2] is EvidenceObject thirdSkill ? (thirdSkill.Get("skillName") as EvidenceText)?.Value : null;
                third ??= SupplementalNames(template).ElementAtOrDefault(2);
                return $"{name} · {third ?? "第三词条"} · {ItemEffectLabels.Describe(term, template)}";
            }
        }
        // A trigger can outlive the loadout snapshot (e.g. inherited ink damage).
        if (term is { Component: ItemComponent.WeaponTrigger, TriggerId: "buff_wpn_pistol_0013_up" } &&
            Template != "wpn_pistol_0013")
            return $"明日之星 · {SupplementalNames("wpn_pistol_0013")[2]} · {ItemEffectLabels.Describe(term, "wpn_pistol_0013")}";
        string Affix(int i, string fallback) => Affixes.Length > i && Affixes[i].Length > 0 ? Affixes[i] : fallback;
        var effect = ItemEffectLabels.Describe(term, Template);
        return term.Component switch
        {
            ItemComponent.First => $"{Weapon} · {Affix(0, effect)}",
            ItemComponent.Second => $"{Weapon} · {Affix(1, effect)}",
            ItemComponent.Third or ItemComponent.WeaponTrigger => $"{Weapon} · {Affix(2, "第三词条")} · {effect}",
            ItemComponent.Suit or ItemComponent.SuitTrigger => $"套装效果 · {Suit} · {effect}",
            _ => $"装备 · {effect}"
        };
    }

    // SkillPatchTable (1.7.2) for weapons missing skilllist in the shipped display catalog.
    // Names only. An unavailable affix can never create a contribution.
    private static string[] SupplementalNames(string template) => template switch
    {
        "wpn_claym_0018" => ["智识提升·大", "寒冷伤害提升·大", "效益·落墨添彩"],
        "wpn_claym_0019" => ["智识提升·大", "寒冷伤害提升·大", "效益·秘辛史话"],
        "wpn_funnel_0016" => ["智识提升·大", "终结技充能效率提升·大", "迸发·陷坚挫锐"],
        "wpn_funnel_0018" => ["智识提升·大", "终结技充能效率提升·大", "效益·回环"],
        "wpn_funnel_0019" => ["敏捷提升·大", "攻击提升·大", "迸发·猎人本能"],
        "wpn_funnel_0020" => ["敏捷提升·大", "自然伤害提升·大", "迸发·长夜拂晓"],
        "wpn_pistol_0013" => ["力量提升·中", "终结技充能效率提升·中", "强攻·全般支援"],
        "wpn_lance_0014" => ["意志提升·大", "治疗效率提升·大", "医疗·闪耀帷幕"],
        "wpn_lance_0016" => ["意志提升·大", "治疗效率提升·大", "追袭·大英雄"],
        "wpn_lance_0017" => ["力量提升·大", "自然伤害提升·大", "流转·甘甜动能"],
        "wpn_lance_0018" => ["力量提升·大", "终结技充能效率提升·大", "迸发·划破天际"],
        "wpn_sword_0021_ink" => ["敏捷提升·大", "攻击提升·大", "附术·长愿"],
        "wpn_sword_0023" => ["力量提升·中", "治疗效率提升·中", "医疗·甜与梦"],
        "wpn_sword_0024" => ["意志提升·大", "电磁伤害提升·大", "迸发·聚合效益"],
        "wpn_sword_0025" => ["意志提升·大", "攻击提升·大", "附术·垂星渡野"],
        "wpn_sword_0026" => ["主能力提升·大", "源石技艺强度提升·大", "强攻·明日之愿"],
        _ => []
    };
}
