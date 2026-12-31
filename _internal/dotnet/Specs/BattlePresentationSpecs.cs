using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

internal static class BattlePresentationSpecs
{
    public static void Run(Action<bool, string> check)
    {
        var rules = (EvidenceObject)EvidenceJson.Parse("""{"skills":{"skill":{"duration_frames":60}}}""");
        var hit = (EvidenceObject)EvidenceJson.Parse("""{"event_type":"damage","event_key":"skill","ts_ms_from_start":100}""");
        TimelineSkill skill = new("a", 0, 5, "test", "战技", "skill", null, [hit]);
        var reference = SkillFrameReference.For(skill, rules)!;
        check(BattleEvidence.Number(reference.Get("anchor_ms")) == 100 && BattleEvidence.Number(reference.Get("end_ms")) == 2100 && skill.Start == 0 && skill.End == 5, "Fallback is first-hit plus configured frames and preserves canonical interval");
        check(SkillFrameReference.For(skill with { Cast = (EvidenceObject)EvidenceJson.Parse("""{"skill_key":"skill","ts_ms_from_start":0,"end_ms_from_start":0}""") }, rules) is null, "Complete zero-length lifecycle remains authoritative");
        check(SkillFrameReference.For(skill with { Events = [new EvidenceObject(hit.Fields.ToDictionary(pair => pair.Key, pair => pair.Key == "event_key" ? (EvidenceValue)new EvidenceText("skill_proj") : pair.Value))] }, rules) is null, "Projectile keys never inherit a parent's frame rule");
        var noHit = SkillFrameReference.For(skill with { Events = [(EvidenceObject)EvidenceJson.Parse("""{"event_key":"skill","event_type":"cast"}""")] }, rules)!;
        check(noHit.Get("anchor_ms") is EvidenceNull && noHit.Get("end_ms") is EvidenceNull, "No hit never invents a drawn interval");
        var report = (EvidenceObject)EvidenceJson.Parse("""{"participants":[{"character_key":"a","total_damage":200}],"role_skill_stats":[{"character_key":"a","skill_key":"unknown","skill_name":"记录技能","cast_count":3,"total_damage":50,"avg_damage":16.5,"max_damage":30}]}""");
        var before = PythonSortedJson.Serialize(report); var row = SkillComposition.Build(report).Single();
        check(BattleEvidence.Number(row.Get("damage_percent")) == 25 && BattleEvidence.Number(row.Get("cast_count")) == 3 && BattleEvidence.Number(row.Get("avg_damage")) == 16.5, "Composition uses participant damage denominator and keeps supplied cast statistics");
        check(SkillComposition.Build(report, "b").Count == 0 && before == PythonSortedJson.Serialize(report), "Composition filter is read-only");
        var events = (EvidenceObject)EvidenceJson.Parse("""
            {"participants":[{"character_key":"a","total_damage":10}],"role_skill_stats":[
             {"character_key":"a","skill_key":"buff_physical_do_crushed","total_damage":4},
             {"character_key":"a","skill_key":"chr_0037_minghe_specialfracture_thunderskill","total_damage":3},
             {"character_key":"a","skill_key":"buff_physical_airborne","total_damage":2},
             {"character_key":"a","skill_key":"buff_equipsuit_physuit_01","total_damage":1}]}
            """);
        var names = SkillComposition.Build(events);
        check(names.Select(x => ((EvidenceText)x.Get("display_skill")).Value).SequenceEqual(
            ["猛击", "殷雷 · 引爆", "击飞", "点剑 · 套装效果"]) &&
            names[0].Get("skill_key") is EvidenceText { Value: "buff_physical_do_crushed" } &&
            BattleEvidence.Number(names[0].Get("damage_percent")) == 40,
            "Skill composition names independent hits without changing their raw keys, ordering or totals");
        check(TimelineSkills.Label("chr_0031_mifu_normalskill_3").Name == "清波三艺 · 开天" &&
            TimelineSkills.Label("buff_chr_0030_zhuangfy_sword_triggerd_ult").Name == "青霆剑 · 天理合真" &&
            TimelineSkills.Label("buff_common_cryst_triggered_physical_break").Name == "碎冰" &&
            TimelineSkills.Label("buff_test").Name == "buff_test" && row.Get("display_skill") is EvidenceText { Value: "记录技能" },
            "Casts, children and reactions use reviewed names, preserving the original fallback for unknown keys");
        check(TimelineSkills.Label("buff_common_originum_frozen").Name == "源石结晶 · 击碎" &&
            TimelineSkills.Label("buff_chr_0028_wulfa_normal_bleed_effect").Name == "爪印斫痕" &&
            TimelineSkills.Label("buff_chr_0032_lizhiyan_combo_skill_seal_listener").Name == "应龙四式 · 囹圄" &&
            TimelineSkills.Label("buff_chr_0032_lizhiyan_ultimate_skill_inaura_attack").Name == "破晦阵 · 集束打击",
            "Buff damage uses the localized mechanism or named sub-action, not the technical action type");
        var execution = (EvidenceObject)EvidenceJson.Parse("""
            {"participants":[{"character_key":"chr_0002_endminm","total_damage":10}],
             "casts":[{"character_key":"chr_0002_endminm","skill_key":"chr_0002_endminm_power_attack","is_heavy_or_execution":true}],
             "role_skill_stats":[{"character_key":"chr_0002_endminm","skill_key":"chr_0002_endminm_power_attack","total_damage":10}]}
            """);
        check(TimelineSkills.Build(execution).Single() is { Category: "重击", Name: "毁伤序列 · 处决" } &&
            SkillComposition.Build(execution).Single().Get("display_skill") is EvidenceText { Value: "毁伤序列 · 处决" },
            "Distinguish a verified execution in composition and on the original combined heavy-attack track");
        var temporary = Directory.CreateTempSubdirectory("endfield-frame-rules-");
        try
        {
            ResourceFiles resources = new(temporary.FullName); check(((EvidenceObject)SkillFrameReference.Rules(resources).Get("skills")).Fields.Count == 0, "Missing optional frame resource has no fallback");
            var path = resources.PathFor("data/local_semantics/skill_frame_rules.json"); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{\"schema_version\":2,\"frames_per_second\":30}");
            var rejected = false; try { SkillFrameReference.Rules(resources); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "Unsupported frame schema is reported");
        }
        finally { temporary.Delete(true); }
    }
}
