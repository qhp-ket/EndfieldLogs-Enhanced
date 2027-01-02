using System.Text.RegularExpressions;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.History;

// Display only. A damage action can have a skill name without being a cast of that skill.
// Keep the raw key, group and category used by the timeline and the parser separate.
internal static partial class SkillDisplayNames
{
    // Personal resistance ignore and a target debuff share the same resistance zone.
    // Only the active effect id identifies the passive; a trigger or blackboard key can be shared.
    internal static (string Source, string Name)? ResistanceIgnore(string key) => key switch
    {
        "buff_chr_0016_laevat_ignore_fire_resist" => ("天赋 · 灼心", "灼热抗性无视"),
        "buff_chr_0030_zhuangfy_potential5" => ("潜能 · 风云之变", "电磁抗性无视"),
        _ => null
    };

    internal static string? Mechanism(string key) => ResistanceIgnore(key)?.Name ?? key switch
    {
        "buff_physical_airborne" => "击飞",
        "buff_common_airborne_with_lightning" => "击飞 · 雷击",
        "buff_common_knockdown_with_lightning" => "倒地 · 雷击",
        "buff_common_burning_status" => "燃烧",
        "buff_common_bleed" => "流血",
        "buff_common_knockback_damage" => "击退伤害",
        "sk_wpn_lance_0010" => "骁勇 · 巧技·美德盈利",
        "buff_physical_knockdown" => "倒地",
        "buff_physical_do_crushed" or "buff_physical_crushed" => "猛击",
        "buff_physical_do_fracture" => "碎甲",
        "buff_common_cryst_triggered_physical_break" => "碎冰",
        "buff_common_originum_frozen" => "源石结晶 · 击碎",
        "buff_equipsuit_physuit_01" => "点剑 · 套装效果",
        "buff_eny_0045_agtrinit_has_minion_marker" => "三位一体 · 标记",
        "buff_eny_0127_bigents_slowdot" => "幽林之怒 · 持续伤害",
        "buff_common_fire_fire_triggered" => "灼热爆发",
        "buff_common_cryst_cryst_triggered" or "buff_common_cryst_cryst_triggered_infinity_lv008"
            or "buff_common_cryst_cryst_triggered_infinity_rdg003" or "buff_common_cryst_cryst_triggered_infinity_train" => "寒冷爆发",
        "buff_common_natural_natural_triggered" or "buff_common_natural_natural_triggered_typhoea" => "自然爆发",
        "buff_common_pulse_pulse_triggered" => "电磁爆发",
        "buff_common_fire_triggered" or "buff_common_fire_cryst_triggered" or "buff_common_fire_pulse_triggered"
            or "buff_common_fire_natural_triggered" or "buff_common_fire_fire_burning_triggered" => "燃烧",
        "buff_common_pulse_triggered" or "buff_common_pulse_cryst_triggered" or "buff_common_pulse_fire_triggered"
            or "buff_common_pulse_natural_triggered" or "buff_common_pulse_pulse_conduct_triggered_do" => "导电",
        "buff_common_cryst_triggered" or "buff_common_cryst_fire_triggered" or "buff_common_cryst_pulse_triggered"
            or "buff_common_cryst_natural_triggered" or "buff_common_cryst_cryst_frozen_triggered_do" => "冻结",
        "buff_common_natural_triggered" or "buff_common_natural_fire_triggered" or "buff_common_natural_cryst_triggered"
            or "buff_common_natural_pulse_triggered" or "buff_common_natural_natural_corrupt_do" => "腐蚀",
        "buff_chr_0014_aurora_ultimate_skill_dmg" => "凛冽寒霜 · 冰雪地带",
        "buff_chr_0015_lifeng_talent_2" => "伏魔",
        "chr_0016_laevat_dung_abilityentity" => "莱万汀 · 目标生命上限伤害",
        "buff_chr_0020_meurs_potential_1" => "多重战备",
        "chr_0020_meurs_talent_shockwave" => "全局思维 · 冲击波",
        "buff_chr_0028_wulfa_combo_2_damage" => "燎影时刻 · 第二次",
        "buff_chr_0028_wulfa_normal_bleed" or "buff_chr_0028_wulfa_normal_bleed_effect" => "爪印斫痕",
        "buff_chr_0028_wulfa_normal_bleed_crit_extra_damage" => "沸血",
        "buff_chr_0028_wulfa_ult_critical_firedamage" => "“利爪”奇袭 · 灼热伤害",
        "buff_chr_0030_zhuangfy_combo_skill_target_mark" => "一息万变 · 标记",
        "buff_chr_0030_zhuangfy_power_attack_blow" => "疾电法 · 处决",
        "buff_chr_0030_zhuangfy_sword_triggerd" => "青霆剑",
        "buff_chr_0030_zhuangfy_sword_triggerd_ult" => "青霆剑 · 天理合真",
        "buff_chr_0032_lizhiyan_combo_skill_seal_total" or "buff_chr_0032_lizhiyan_combo_skill_seal_listener" => "应龙四式 · 囹圄",
        "buff_chr_0032_lizhiyan_combo_skill_seal_finisher" or "buff_chr_0032_lizhiyan_combo_skill_seal_finisher_wisd" => "应龙四式 · 爆炸",
        "buff_chr_0032_lizhiyan_combo_skill_seal2" or "buff_chr_0032_lizhiyan_combo_skill_seal_bunshin_end_listener" => "应龙四式 · 提前引爆",
        "buff_chr_0032_lizhiyan_ultimate_skill_inaura_attack" => "破晦阵 · 集束打击",
        "buff_chr_0033_camille_normal_skill_delay_damage" => "衔火血翼 · 爆裂",
        "chr_0034_typhoea_archery_projectile_bounce_projhit" => "猎矢 · 弹射",
        "buff_chr_0035_liino_comboskill_ultskill_hit" => "悦心音调 · 高歌姿态",
        "buff_chr_0036_jsspsi_ayao_big_attack_logic" => "谁都不许扫兴 · 墨龙",
        "buff_chr_0036_jsspsi_ink_triggered" or "buff_chr_0036_jsspsi_xianjing_inkdamage" => "笔意 · 爆发",
        "buff_chr_0036_jsspsi_xianjing_linkboom_ex" => "墨魂 · 爆发",
        "chr_0037_minghe_specialfracture_thunderskill" => "殷雷 · 引爆",
        _ => null
    };

    // Resolve a child action against an existing localized group, without attaching it to a cast.
    internal static string? Child(string key, EvidenceObject groups)
    {
        var raw = key.StartsWith("buff_chr_", StringComparison.Ordinal) ? key[5..] : key;
        if (!raw.StartsWith("chr_", StringComparison.Ordinal)) return null;
        var start = raw.IndexOf('_', 9);
        if (start < 0) return null;
        var tail = raw[(start + 1)..];
        var (kind, part) = tail switch
        {
            "dash_attack" or "dash_attack_projhit" or "dash_attack_projhit02" => ("NormalAttack", "闪避攻击"),
            "power_attack" or "power_attack02_projhit" => ("NormalAttack", "处决"),
            "extra_attack" or "extra_attack_projhit" => ("NormalAttack", "追加攻击"),
            "ultimate_skill_arrowrain" => ("UltimateSkill", "箭雨"),
            "ultimate_skill_arrowrain_sub1" => ("UltimateSkill", "箭雨 · ①"),
            "ultimate_skill_arrowrain_sub2" => ("UltimateSkill", "箭雨 · ②"),
            "ultimate_skill_maintarget_projhit" => ("UltimateSkill", "主目标"),
            "ultimate_skill_subtarget_projhit" => ("UltimateSkill", "次目标"),
            "ult_skill_projhit" => ("UltimateSkill", "弹体命中"),
            "ult_skill_normal_bomb_projhit" => ("UltimateSkill", "炸弹"),
            "ultimate_skill" or "ultimate_skill_plus" or "ult_delay_damage" => ("UltimateSkill", "追加伤害"),
            "combo_skill" or "combo_skill_hit" or "combo_skill_ring_hit" => ("ComboSkill", "命中"),
            "combo_skill_finish" => ("ComboSkill", "收招"),
            "combo_skill_boom" => ("ComboSkill", "爆炸"),
            "normal_skill" or "normal_skill_frozen" or "normal_skill_ult_hit" => ("NormalSkill", "命中"),
            "normal_skill_phantom" or "normal_skill_phantom_main" => ("NormalSkill", "幻影"),
            "normal_skill_spread_fire" => ("NormalSkill", "蔓延"),
            _ => ("", "")
        };
        return kind.Length > 0 && groups.Get(raw[..(start + 1)] + kind) is EvidenceArray { Items: [EvidenceText name, ..] }
            ? name.Value + " · " + part : null;
    }

    [GeneratedRegex(@"\A([a-z]+)(?:_?(\d+))?\z")] private static partial Regex Suffix();

    internal static string Detail(string key, string suffix)
    {
        var named = key switch
        {
            "chr_0031_mifu_normalskill_1" => "断云",
            "chr_0031_mifu_normalskill_2" => "追形",
            "chr_0031_mifu_normalskill_3" => "开天",
            _ => null
        };
        if (named != null || suffix.Length == 0) return named ?? "";
        var match = Suffix().Match(suffix);
        if (match.Success && Simple(match.Groups[1].Value) is string group)
            return group + (match.Groups[2].Success ? "·" + match.Groups[2].Value : "");
        return suffix switch
        {
            "abilityentity_attack2" => "袭扰",
            "abilityentity_finish1" or "abilityentity_finish2" or "abilityentity_finish3" or "abilityentity_finish4" => "决胜 · " + suffix[^1],
            "abilityentity_end" => "分身收招",
            "1_abilityrange" or "2_abilityrange" or "3_abilityrange" or "4_abilityrange" => "范围 · " + suffix[0],
            "sword_projhit" => "剑击",
            "abilityrange_first" => "首次命中",
            "inkmark_projhit" => "笔意",
            "inboom_projhit" => "爆发",
            "inkmove_2" => "收笔",
            "soundwave_02_projhit" or "soundwave_projhit" => "声波",
            "1_skill" => "第一次",
            "attack1_projhit" or "attack2_projhit" => "弹体命中",
            "powerattack_projhit" => "处决",
            "lance_back" => "回收雷枪",
            "robot_projhit" => "小嘀嗒",
            "projhit_FireSpellInfiction" => "灼热附着",
            "water_projhit" or "water_projhit_damage" => "水流命中",
            "water_projhit_1" or "water_projhit_2" => "水流命中 · " + suffix[^1],
            "projhit_l" => "左侧弹体",
            "projhit_r" => "右侧弹体",
            "sheep_projhit" => "多利先生",
            "bomb_potential3" => "爆炸 · 三潜",
            "abilityrange_blackhole" => "牵引范围",
            "1_projhit" or "2_projhit" or "3_projhit" or "4_projhit" => "弹体命中 · " + suffix[0],
            "projhit_damage_01" or "projhit_damage_02" => "弹体命中 · " + suffix[^1],
            "projhit_hit" or "projhit_witheff" or "projhit_vfx" or "start_projhit_eny" or "01_projhit" or "02_projhit" => "弹体命中",
            "plus_projhit" => "强化弹体",
            "abilityrange_1_1" or "abilityrange_1_1_potential_3" => "范围",
            "skin_ink" => "",
            _ => suffix
        };
    }

    private static string? Simple(string word) => word switch
    {
        "projhit" or "endprojectilehit" => "弹体命中",
        "abilityrange" => "范围", "laser" => "激光", "total" => "合计", "seal" => "印记",
        "finisher" or "end" => "收招", "start" => "起手", "hit" => "命中",
        "explode" or "explosion" or "boom" or "bomb" => "爆炸",
        "abentity" or "abilityentity" => "追加伤害", "persistentdamage" => "持续伤害",
        "sheep" => "多利先生", "block" or "defend" => "格挡",
        _ => null
    };
}
