using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

internal static class BattlePresentationSpecs
{
    private static void CheckSkillSources(Action<bool, string> check)
    {
        var weapon = new ItemTerm(ItemComponent.WeaponTrigger, "atk", "buff_wpn_sword_0012_atk_up");
        var effects = new ExternalEffectContribution[]
        {
            new ExternalEffectContribution("a", .1, null).WithSkillSource("buff_chr_0029_pograni_talent1", "atk"),
            new ExternalEffectContribution("a", .3, null).WithSkillSource(weapon.TriggerId!, "atk", weapon)
        };
        var shares = LogMarginalAllocation.Allocate("b", 140, new Dictionary<string, double> { ["atk"] = 1.4 },
            new Dictionary<string, IReadOnlyList<ExternalEffectContribution>> { ["atk"] = effects },
            new Dictionary<string, double> { ["atk"] = .4 }, false);
        var totals = shares.SupportTerms("a")!;
        check(totals.Fields.Count == 2 && Math.Abs(BattleEvidence.Number(totals.Get(effects[1].SkillSource!))!.Value - 30) < 1e-8 &&
            Math.Abs(shares.Contributions["a"] - 40) < 1e-8, "One multiplier retains each accepted skill and item independently");

        var hit = (EvidenceObject)EvidenceJson.Parse("""
            {"_skill_gains":{"a":{"buff_physical_do_fracture||vuln_taken|":100,"other||atk|":20}},
             "_support_ratio":0.5,"status_arts":[{"provider":"a","event_key":"buff_physical_do_fracture","arts_credit":40,
              "sources":[{"character_key":"b","points":60,"value":40,
              "origins":{"buff_chr_0037_minghe_talent_2_effectbuff||arts_strength|":45,"||arts_strength|5arts_strength":15}}]}]}
            """);
        var caster = SkillGains.Support(hit, "a");
        SkillGains.Debit(caster, "buff_physical_do_fracture", 12);
        var donor = SkillGains.Support(hit, "b");
        check(caster["other||atk|"] == 10 && caster["buff_physical_do_fracture||vuln_taken|"] == 28 &&
            donor["||arts_strength|5arts_strength"] == 2.5 && donor.Values.Sum() == 10,
            "Nested arts follow both retention stages and resource payment only debits the settled status");
        check(SkillGains.Id("combo::packet/session/12/45", "", "combo") == SkillGains.Id("combo", "", "combo"),
            "Packet identity cannot fragment one terminal effect");
    }

    private static void CheckSkillCredits(Action<bool, string> check)
    {
        var sample = (EvidenceObject)EvidenceJson.Parse("""
            {"timeline_events":[
             {"event_type":"damage","event_key":"a_ultimate_skill","event_group_key":"cast","source_character_key":"a",
              "rdps_contributions":[{"character_key":"a","rdmg_sources":{"attacker":10,"support":3},
              "support_terms":{"buff_wpn_sword_0012_atk_up||atk|4atk|buff_wpn_sword_0012_atk_up":3}},
              {"character_key":"b","rdmg_sources":{"attacker":0,"support":2,"resource":4},
               "support_terms":{"buff_chr_0037_minghe_potential_3||dmg_inc|":2},
               "resource_terms":{"chr_0037_minghe_specialfracture_thunderskill":4},
               "resource_weights":{"chr_0037_minghe_specialfracture_thunderskill":1.75}}]},
             {"event_type":"damage","event_key":"a_ultimate_skill","event_group_key":"cast","source_character_key":"a",
              "rdps_contributions":[{"character_key":"a","rdmg_sources":{"attacker":5,"support":0}},
              {"character_key":"b","rdmg_sources":{"attacker":0,"support":1,"resource":2},
               "resource_terms":{"chr_0037_minghe_specialfracture_thunderskill":2}}]},
             {"event_type":"damage","event_key":"a_ultimate_skill","event_group_key":"next","source_character_key":"a",
              "rdps_contributions":[{"character_key":"a","rdmg_sources":{"attacker":12,"support":0}}]}]}
            """);
        var before = PythonSortedJson.Serialize(sample);
        var rows = SkillContributionComposition.Build(sample);
        check(rows.Sum(r => r.Total) == 39 && PythonSortedJson.Serialize(sample) == before, "Endpoint rows conserve and never edit the selected view");
        check(rows.Single(r => r.Section == "直伤区") is { Category: "终结", Total: 27, Count: 2, Maximum: 15 },
            "Multiple hits of a cast count once and retain the peak cast");
        check(rows.Single(r => r.Section == "资源区") is { Owner: "b", Skill: "导电 → 殷雷", Category: "天赋", Total: 6, Count: 1, Weight: 1.75 },
            "Resource endpoint merges conversions without following their history");
        check(SkillContributionComposition.Build(sample, mergeCategories: true).Single(r => r.Section == "资源区").Weight == 1.75,
            "Merged resource weight is independent of the damage of subsequent hits");
        check(rows.Any(r => r is { Owner: "a", Section: "拐力区", Category: "武器装备", Total: 3 }) &&
            rows.Any(r => r is { Owner: "b", Category: "潜能", Total: 2 }) &&
            rows.Any(r => r is { Owner: "b", Skill: "未细分", Total: 1 }), "Separate self support, potentials and unsupported old rows");
    }

    private static void CheckReactionOrigins(Action<bool, string> check)
    {
        var sample = (EvidenceObject)EvidenceJson.Parse("""
            {"timeline_events":[
              {"event_type":"damage","event_key":"buff_physical_airborne","source_character_key":"chr_0005_chen",
               "source_skill_key":"chr_0005_chen_combo_skill","rdps_contributions":[{"character_key":"chr_0005_chen","rdmg_sources":{"attacker":2}}]},
              {"event_type":"damage","event_key":"buff_physical_airborne","source_character_key":"chr_0005_chen",
               "source_skill_key":"chr_0005_chen_normal_skill","rdps_contributions":[{"character_key":"chr_0005_chen","rdmg_sources":{"attacker":3}}]},
              {"event_type":"damage","event_key":"buff_physical_airborne","source_character_key":"chr_0005_chen",
               "rdps_contributions":[{"character_key":"chr_0005_chen","rdmg_sources":{"attacker":4}}]},
              {"event_type":"damage","event_key":"chr_0037_minghe_specialfracture_thunderskill","source_character_key":"chr_0037_minghe",
               "rdps_contributions":[{"character_key":"chr_0037_minghe","rdmg_sources":{"attacker":5}},
                {"character_key":"chr_0004_pelica","rdmg_sources":{"support":6},"support_terms":{"buff_common_pulse_pulse_conduct_triggered_do|chr_0004_pelica_combo_skill_projhit|vuln_taken|":6}},
                {"character_key":"chr_0005_chen","rdmg_sources":{"resource":7},
                 "resource_terms":{"buff_physical_do_fracture|chr_0029_pograni_normal_skill|":4,"buff_common_pulse_pulse_conduct_triggered_do|chr_0004_pelica_combo_skill_projhit|":3},
                 "resource_weights":{"buff_physical_do_fracture|chr_0029_pograni_normal_skill|":2}}]}]}
            """);
        var rows = SkillContributionComposition.Build(sample);
        check(rows.Sum(r => r.Total) == 27 && rows.Any(r => r is { Skill: "击飞", Category: "连携", Total: 2 })
            && rows.Any(r => r is { Skill: "击飞", Category: "战技", Total: 3 })
            && rows.Any(r => r is { Skill: "击飞", Category: "其他", Total: 4 }), "One reaction can have different or absent original skills");
        check(rows.Any(r => r is { Skill: "殷雷 · 引爆", Category: "天赋", Total: 5 })
            && rows.Any(r => r is { Skill: "导电", Category: "连携", Section: "拐力区", Total: 6 }),
            "Talent and non-damaging conduction use their own endpoints");
        check(rows.Any(r => r is { Skill: "破防 → 碎甲", Category: "战技", Owner: "chr_0005_chen", Weight: 2 })
            && rows.Any(r => r is { Skill: "导电", Category: "连携", Section: "资源区", Total: 3 }),
            "Status payouts follow the exact application, independently of the damage dealer and supplier");
    }

    public static void Run(Action<bool, string> check)
    {
        CheckReactionOrigins(check);
        CheckSkillSources(check);
        CheckSkillCredits(check);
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
