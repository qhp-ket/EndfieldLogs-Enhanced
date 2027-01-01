using EndfieldLogs.Core.Allocation;

namespace EndfieldLogs.Runtime.History;

// Labels describe the credited effect, not the element of the hit that used it.
// Several passives grant the same stat twice under distinct trigger conditions.
internal static class ItemEffectLabels
{
    internal static string Describe(ItemTerm term, string weapon)
    {
        var label = Attribute(term.Effect);
        if (term.Component == ItemComponent.Third)
        {
            if (weapon is "wpn_sword_0014" or "wpn_pistol_0008" or "wpn_pistol_0009" or
                "wpn_lance_0011" or "wpn_funnel_0019" && term.Effect.StartsWith("dmg_inc", StringComparison.Ordinal))
                label = "法术伤害提升";
            return "常驻" + label;
        }
        if (term.Component is not (ItemComponent.WeaponTrigger or ItemComponent.SuitTrigger) ||
            term.Effect is "break_all" or "fragile_all" or "extra_physical") return label;
        return term.TriggerId switch
        {
            "buff_equipsuit_combosuit_01_adddamage" => "全队伤害提升",
            "buff_equipsuit_expend_spelldamage" => "法术伤害提升",
            "buff_wpn_claym_0013_normal_skill" => "战技附着后寒冷增伤",
            "buff_wpn_claym_0013_combo_skill" => "连携命中后寒冷增伤",
            "buff_wpn_claym_0017_dmgup" => "物理脆弱后技艺提升",
            "buff_wpn_claym_0017_dmgup2" => "猛击后物理增伤",
            "buff_wpn_claym_0018_enemyvul" => "定身后目标易伤",
            "buff_wpn_claym_0018_comboimbue" => "下次连携技增伤",
            "buff_wpn_funnel_0004_up" => "全队物理和电磁增伤",
            "buff_wpn_funnel_0009_magic_up_ult" => "终结技后法术增伤",
            "buff_wpn_funnel_0009_magic_up_combo" or "buff_wpn_lance_0011_combo_magic_up" => "连携技后法术增伤",
            "buff_wpn_funnel_0015_combo" => "消耗异常后战技电磁增伤",
            "buff_wpn_funnel_0015_ultimate" => "终结技后战技电磁增伤",
            "buff_wpn_funnel_0016_will_atk" => "法术爆发后法术易伤",
            "buff_wpn_funnel_0016_will_dmg" => "法术脆弱后法术易伤",
            "buff_wpn_funnel_0016_wisd_atkup" => "法术脆弱后攻击力提升",
            "buff_wpn_funnel_0016_wisd_natureup" => "法术附着后法术增伤",
            "buff_wpn_funnel_0018_layer" => "自身攻击力提升",
            "buff_wpn_funnel_0018_layer_teammates" => "队友攻击力提升",
            "buff_wpn_funnel_0020_intensityup" => "法术爆发后自然增伤",
            "buff_wpn_funnel_0020_maxup" => "满层额外自然增伤",
            "buff_wpn_lance_0007_dmgup" => "自身物理和灼热增伤",
            "buff_wpn_lance_0007_dmgup2" => "全队物理和灼热增伤",
            "buff_wpn_lance_0011_normal_magic_up" => "战技后法术增伤",
            "buff_wpn_lance_0012_noguard" => "对破防目标增伤",
            "buff_wpn_lance_0018_naturalup" => "自然爆发后自然增伤",
            "buff_wpn_lance_0018_spellup" => "全队法术增伤",
            "buff_wpn_pistol_0013_up" => "全队物理和法术增伤",
            "buff_wpn_sword_0005_atk_up_up" => "物理异常后攻击力提升",
            "buff_wpn_sword_0012_atk_up" => "全队攻击力提升",
            "buff_wpn_sword_0014_magic_up_ex" => term.Effect == "arts_strength" ? "触发源石技艺强度提升" : "触发法术伤害提升",
            "buff_wpn_sword_0016_owner" => "自身物理增伤",
            "buff_wpn_sword_0016_team" => "队友物理增伤",
            "buff_wpn_sword_0019_up" => "全队灼热和电磁增伤",
            "buff_wpn_sword_0022_layer" => "狼血叠层增伤",
            "buff_wpn_sword_0022_final" => "狼血满层额外增伤",
            "buff_wpn_sword_0026_celebration" => "憧憬 · " + label,
            _ => term.Component == ItemComponent.WeaponTrigger ? "触发" + label : label
        };
    }

    private static string Attribute(string effect)
    {
        var dot = effect.IndexOf('.');
        var element = dot < 0 ? "" : effect[(dot + 1)..] switch
        {
            "physical" => "物理", "cryst" => "寒冷", "pulse" => "电磁", "natural" => "自然",
            "fire" => "灼热", "ether" => "源石", "arts" or "spell" => "法术", _ => ""
        };
        return (dot < 0 ? effect : effect[..dot]) switch
        {
            "str" => "力量提升", "agi" => "敏捷提升", "wisd" => "智识提升", "will" => "意志提升",
            "str_pct" => "力量百分比提升", "agi_pct" => "敏捷百分比提升",
            "wisd_pct" => "智识百分比提升", "will_pct" => "意志百分比提升",
            "break_all" => "破防后全能力提升", "fragile_all" => "物理脆弱后全能力提升",
            "def" => "防御力提升", "atk" => "攻击力提升", "arts_strength" => "源石技艺强度提升",
            "normal" => "普通攻击伤害提升", "skill" => "战技伤害提升", "ultimate" => "终结技伤害提升",
            "combo_skill" => "连携技伤害提升", "extra_physical" => "额外物理伤害",
            "dmg_inc" or "prod_dmg_inc" => element + "伤害提升", "combo" => "连击增伤",
            "amp" => element + "增幅", "fragile" => element + "脆弱",
            "vuln_taken" or "prod_vuln_taken" => element + "易伤",
            _ => "未细分"
        };
    }
}
