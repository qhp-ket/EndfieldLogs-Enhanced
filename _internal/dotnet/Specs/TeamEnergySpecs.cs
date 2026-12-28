using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Realtime;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Tracing;

internal static class TeamEnergySpecs
{
    private static EvidenceObject Energy(EvidenceObject snapshot, string actor) => (EvidenceObject)((EvidenceArray)snapshot.Get("participants"))
        .Items.OfType<EvidenceObject>().Single(row => row.Get("character_key") is EvidenceText key && key.Value == actor).Get("energy");

    public static void Run(Action<bool, string> check, ResourceFiles files)
    {
        files = new ResourceFiles(files.PathFor("energy-fixture"));
        Directory.CreateDirectory(files.PathFor("data/local_tables"));
        File.WriteAllText(files.PathFor("data/local_tables/NumIdStrTable.json"), """
            {"skill_id":{"dic":{"1":"chr_0031_mifu_attack3","2":"chr_0031_mifu_attack4",
                "3":"chr_0029_pograni_attack4","4":"chr_0029_pograni_attack5",
                "5":"chr_0030_zhuangfy_attack3","6":"chr_0030_zhuangfy_attack5",
                "7":"chr_0030_zhuangfy_attack2_ult","8":"chr_0030_zhuangfy_attack3_ult",
                "9":"chr_0030_zhuangfy_normal_skill_ult","10":"chr_0016_laevat_attack5",
             "11":"chr_0016_laevat_ult_attack4","12":"chr_0034_typhoea_floating_attack5_01_projhit",
             "240":"chr_0013_aglina_attack1_projhit","241":"chr_0013_aglina_attack2_projhit"}},
             "buff_id":{"dic":{"240":"buff_common_dash_behit_listener"}}}
            """);
        var directory = files.PathFor("data/local_semantics");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "team_energy_rules.json"), """
            {"skills":{"chr_0031_mifu_normalskill_1":{"cost":100},"chr_0031_mifu_normalskill_2":{"cost":50},
                "chr_0030_zhuangfy_normal_skill_ult":{"cost":100}}}
            """);
        string[] lines = [
            "[00:00:00.950] SKILL_CAST_START skill=chr_0031_mifu_normalskill_1 owner=chr_0031_mifu inst=old",
            "[00:00:01.000] OFFICIAL_TIMER_START gameId=challenge source=SC_GAME_MECHANICS_SYNC_CHALLENGE_START challengeStartTs=7",
            "[00:00:01.050] SKILL_CAST_START skill=chr_0031_mifu_normalskill_1 owner=chr_0031_mifu inst=a",
            "[00:00:01.100] HP_V2 #1 src=chr_0031_mifu atk=chr_0031_mifu tgt=eny_0001_test skill=chr_0031_mifu_attack4 hit=60",
            "[00:00:01.150] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=50 source=chr_0031_mifu_normalskill_1",
            "[00:00:01.150] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=35 source=chr_0029_pograni_normal_skill",
            "[00:00:01.200] HP_V2 #2 src=chr_0029_pograni atk=chr_0029_pograni tgt=eny_0001_test skill=chr_0029_pograni_normal_skill hit=40",
            "[00:00:01.220] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=10 source=entity origSource=chr_0029_pograni_ultimate_skill",
            "[00:00:01.230] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=28 source=chr_0031_mifu_attack4",
            "[00:00:01.235] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=50 source=chr_0031_mifu_powerattack",
            "[00:00:01.237] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=10 source=chr_0031_mifu_normalskill_1 origSource=chr_0031_mifu_attack4",
            "[00:00:01.240] ATB_UPDATE owner=chr_0029_pograni reason=AddValue delta=50 source=chr_0029_pograni_power_attack",
            "[00:00:01.245] ATB_UPDATE owner=chr_0029_pograni reason=AddValue delta=20 source=chr_0029_pograni_attack5_projhit",
            "[00:00:01.250] SKILL_CAST_START skill=chr_0031_mifu_normalskill_2 owner=chr_0031_mifu inst=b",
            "[00:00:01.300] ATB_UPDATE owner=chr_0031_mifu reason=SyncCurValue delta=100 source=chr_0031_mifu_attack4",
            "[00:00:01.320] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=10 source=eny_0001_test",
            "[00:00:01.330] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=10",
            "[00:00:01.500] OFFICIAL_TIMER_END gameId=challenge source=SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE isPass=1 passTime=400",
            "[00:00:01.510] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=28 source=chr_0031_mifu_attack4"
        ];
        BattleIngestionStream stream = new(BattleIngestionResources.Load(files));
        stream.Accept(lines.Select((line, index) => (index + 1, line)));
        var analysis = BattleReportAnalysis.Load(files);
        var input = BattleReportInput.Capture(stream);
        var full = analysis.BuildHistorySnapshot(stream, new(2026, 12, 2), "")!;
        var summary = analysis.BuildSnapshot(input, "", summary: true)!;
        var a = Energy(full, "chr_0031_mifu"); var b = Energy(full, "chr_0029_pograni");
        check(a.Get("spent") is EvidenceReal { Value: 150 } && a.Get("refunded") is EvidenceReal { Value: 50 }
            && a.Get("recovered") is EvidenceReal { Value: 0 }, "ATB costs follow the stage, exclude prebattle casts, and refunds require observed gains");
        check(a.Get("heavy_execution") is EvidenceReal { Value: 88 } && b.Get("heavy_execution") is EvidenceReal { Value: 70 },
            "Final normal attacks and both execution spellings share one category outside ordinary recovery");
        check(b.Get("recovered") is EvidenceReal { Value: 45 } && b.Get("refunded") is EvidenceReal { Value: 0 },
            "Skill and summon recovery belong to the original source, never the controlled player");
        check(EvidenceJson.PythonEquals(a, Energy(summary, "chr_0031_mifu")) && EvidenceJson.PythonEquals(b, Energy(summary, "chr_0029_pograni"))
            && summary.Get("energy_events") is EvidenceNull, "Summary and detail have identical ATB totals without publishing individual events in summaries");
        var live = LiveBattleEngine.Load(files, new(2026, 12, 2));
        var chunks = lines.Select(line => line + "\n").ToArray();
        var early = live.Snapshot(chunks[..7], summary: true)!;
        var latest = live.Snapshot(chunks, summary: true)!;
        check(Energy(early, "chr_0031_mifu").Get("spent") is EvidenceReal { Value: 100 }
            && EvidenceJson.PythonEquals(a, Energy(latest, "chr_0031_mifu")) && EvidenceJson.PythonEquals(b, Energy(latest, "chr_0029_pograni"))
            && latest.Get("energy_events") is EvidenceNull, "Incremental summaries include compact energy totals exactly once");
        foreach (var (attack, gain, heavy) in new[] {
            ("attack1", "chr_0029_pograni_combo_skill", false),
            ("attack1", "", false),
            ("attack4", "", true),
            ("attack4", "chr_0031_mifu_attack4", true),
            ("attack_4", "chr_0029_pograni_combo_skill", true),
            ("powerattack", "", true),
            ("power_attack", "", true) })
        {
            BattleIngestionStream battle = new(BattleIngestionResources.Load(files));
            var skill = "chr_0031_mifu_" + attack;
            List<string> test = [lines[1],
                $"[00:00:01.050] SKILL_CAST_START skill={skill} owner=chr_0031_mifu inst=a",
                lines[3].Replace("chr_0031_mifu_attack4", skill)];
            if (gain != "") test.Add($"[00:00:01.150] ATB_UPDATE owner=chr_0031_mifu reason=AddValue delta=35 source={gain}");
            test.Add(lines[6]);
            test.Add(lines[^2]);
            battle.Accept(test.Select((line, i) => (i + 1, line)));
            var report = analysis.BuildHistorySnapshot(battle, new(2026, 12, 2), "")!;
            var blocks = TimelineSkills.Build(report).Where(s => s.Owner == "chr_0031_mifu" && s.Category == "重击").ToArray();
            check(heavy ? blocks.Length == 1 && blocks[0].RawSkill == skill : blocks.Length == 0,
                $"Attack template determines timeline visibility independently of SP: {attack}, {gain}");
            if (gain == "chr_0029_pograni_combo_skill")
                check(Energy(report, "chr_0029_pograni").Get("recovered") is EvidenceReal { Value: 35 }
                    && Energy(report, "chr_0031_mifu").Get("heavy_execution") is EvidenceReal { Value: 0 }
                    && ((EvidenceObject)((EvidenceArray)report.Get("casts")).Items.Single()).Get("recovers_energy") is EvidenceBoolean { Value: false },
                    "An ally's recovery neither labels the controlled cast nor credits it");
        }
        live.Reset();
        check(Energy(live.Snapshot(chunks[..7], summary: true)!, "chr_0029_pograni").Get("recovered") is EvidenceReal { Value: 35 },
            "A new battle discards the last battle's ATB gains");
        var events = ((EvidenceArray)full.Get("energy_events")).Items.Cast<EvidenceObject>().ToArray();
        check(events.Count(row => row.Get("kind") is EvidenceText { Value: "heavy_execution" }) == 5,
            "Heavy and execution gains stay separate even when an intermediate source looks like a refund");
        check(events.Length == 10 && events[1].Get("ts_ms_from_start") is EvidenceInteger { Value: var time } && time == 120
            && events[1].Get("kind") is EvidenceText { Value: "refunded" } && events[2].Get("kind") is EvidenceText { Value: "recovered" },
            "Concurrent ATB evidence preserves line order and uses scaled official time");
        Zhuangfy(check, files, lines[1], lines[^2]);
        AlternateForms(check, files, lines[1], lines[^2]);
        Pograni(check, files, lines[1], lines[^2]);
        TypedSources(check, files);
    }

    private static void Pograni(Action<bool, string> check, ResourceFiles files, string start, string end)
    {
        const string actor = "chr_0029_pograni", skill = actor + "_normal_skill";
        var logic = BattleReportAnalysis.Load(files);
        foreach (var (targets, gains, refund) in new[] { (2, 2, 15), (2, 1, 0), (1, 2, 0) })
        {
            List<string> lines = [start];
            for (var i = 0; i < gains; i++)
                lines.Add($"[00:00:01.100] ATB_UPDATE owner={actor} reason=AddValue delta=15 source={skill} tick=78");
            for (var i = 0; i < targets; i++)
                lines.Add($"[00:00:01.100] HP_V2 #{i+1} src={actor} atk={actor} tgt=eny_0001_test tgtId={200+i} skill={skill} actionId=88 eventInstId=42 hit=50");
            lines.Add(end);
            var stream = new BattleIngestionStream(BattleIngestionResources.Load(files));
            stream.Accept(lines.Select((line, i) => (i + 1, line)));
            var input = BattleReportInput.Capture(stream, new(2026, 12, 28));
            var full = Energy(logic.BuildSnapshot(input, "")!, actor);
            check(full.Get("refunded") is EvidenceReal r && r.Value == refund
                && full.Get("recovered") is EvidenceReal g && g.Value == gains * 15 - refund
                && EvidenceJson.PythonEquals(full, Energy(logic.BuildSnapshot(input, "", summary: true)!, actor)),
                $"Pograni separates the second gain only with multi-target swing evidence: targets={targets}, gains={gains}");
        }
    }

    private static void TypedSources(Action<bool, string> check, ResourceFiles files)
    {
        List<TraceEvent> events = [];
        TraceBridge bridge = new(_ => throw new InvalidOperationException(), new SkillResourceCatalog(files), eventSink: events.Add);
        bridge.Handle((EvidenceObject)EvidenceJson.Parse("""
            {"type":"BattleOpUpdateAtbInfo","timestamp_ms":1200,"owner_id":11,"reason":"AddValue","delta_value":7,
             "template_type":"Buff","template_int_id":240,"orig_template_type":"Skill","orig_template_int_id":240}
            """));
        bridge.Handle((EvidenceObject)EvidenceJson.Parse("""
            {"type":"BattleOpUpdateAtbInfo","timestamp_ms":1250,"owner_id":11,"reason":"AddValue","delta_value":7,
             "template_type":"Buff","template_int_id":241,"orig_template_type":"Buff","orig_template_int_id":240}
            """));
        check(events[0].Data.Get("source") is EvidenceText { Value: "buff_common_dash_behit_listener" }
            && events[0].Data.Get("original_source") is EvidenceText { Value: "chr_0013_aglina_attack1_projhit" }
            && events[1].Data.Get("source") is EvidenceText { Value: "buff_241" }
            && events[1].Data.Get("original_source") is EvidenceText { Value: "buff_common_dash_behit_listener" },
            "Immediate and original ATB sources resolve in their own namespaces, including unknown buff numbers");
    }

    private static void AlternateForms(Action<bool, string> check, ResourceFiles files, string start, string end)
    {
        const string fire = "chr_0016_laevat", wind = "chr_0034_typhoea";
        string[] lines = [
            start,
            $"[00:00:01.010] HP_V2 #1 src={fire} atk={fire} tgt=eny_0001_test skill={fire}_normal_skill hit=100",
            $"[00:00:01.020] HP_V2 #2 src={wind} atk={wind} tgt=eny_0001_test skill={wind}_normal_skill hit=100",
            $"[00:00:01.030] ATB_UPDATE reason=AddValue delta=20 source={fire}_attack5",
            $"[00:00:01.040] ATB_UPDATE reason=AddValue delta=22 source={fire}_ult_attack4",
            $"[00:00:01.050] ATB_UPDATE reason=AddValue delta=20 source={fire}_normal_skill_during_ult",
            $"[00:00:01.060] ATB_UPDATE reason=AddValue delta=7 source=buff_{fire}_gain_sp_on_kill",
            $"[00:00:01.070] ATB_UPDATE reason=AddValue delta=25 source={wind}_floating_attack5_02_projhit",
            $"[00:00:01.080] ATB_UPDATE reason=AddValue delta=25 source=buff_{wind}_normal_attack5_atb_recovered origSource={wind}_normal_skill",
            $"[00:00:01.090] ATB_UPDATE reason=AddValue delta=15 source={wind}_normal_skill_floating_start",
            end
        ];
        BattleIngestionStream stream = new(BattleIngestionResources.Load(files));
        stream.Accept(lines.Select((line, i) => (i + 1, line)));
        var snapshot = BattleReportAnalysis.Load(files).BuildHistorySnapshot(stream, new(2026, 12, 28), "")!;
        var f = Energy(snapshot, fire);
        var w = Energy(snapshot, wind);
        check(f.Get("heavy_execution") is EvidenceReal { Value: 42 } && f.Get("refunded") is EvidenceReal { Value: 20 }
            && f.Get("recovered") is EvidenceReal { Value: 7 }, "Both Laevatain finishers, the refund and the kill gain stay distinct");
        check(w.Get("heavy_execution") is EvidenceReal { Value: 50 } && w.Get("refunded") is EvidenceReal { Value: 15 }
            && w.Get("recovered") is EvidenceReal { Value: 0 }, "Floating finisher and dedicated heavy buff do not inflate Typhoeus refunds");
        var ids = new SkillResourceCatalog(files).CreateIdentityCatalog();
        check(ids.AttackIsHeavyOrExecution(fire + "_attack4") == false && ids.AttackIsHeavyOrExecution(fire + "_ult_attack3") == false
            && ids.AttackIsHeavyOrExecution(wind + "_floating_attack4") == false
            && ids.AttackIsHeavyOrExecution("chr_0017_yvonne_ult_attack_end") == true
            && ids.AttackIsHeavyOrExecution("chr_0017_yvonne_ult_attack3_2") != true, "Alternate chain finishers exclude preliminary strikes");
    }

    private static void Zhuangfy(Action<bool, string> check, ResourceFiles files, string start, string end)
    {
        const string actor = "chr_0030_zhuangfy";
        string[] lines = [
            start,
            $"[00:00:01.001] ATB_UPDATE owner={actor} reason=SyncCurValue atb=200 recoverySpeed=0",
            $"[00:00:01.010] HP_V2 #1 src={actor} atk={actor} tgt=eny_0001_test skill={actor}_normal_skill_ult hit=100",
            $"[00:00:01.020] BUFF_START uid=1 id=buff_{actor}_ult_skill_free owner={actor} src={actor}",
            $"[00:00:01.030] SKILL_CAST_START skill={actor}_normal_skill_ult owner={actor} inst=free",
            $"[00:00:01.100] SKILL_CAST_START skill={actor}_normal_skill_ult owner={actor} inst=paid",
            $"[00:00:01.105] HP_V2 #2 src={actor} atk={actor} tgt=eny_0001_test skill={actor}_normal_skill_ult hit=80",
            "[00:00:01.110] BUFF_END uid=1",
            $"[00:00:01.120] BUFF_START uid=2 id=buff_{actor}_ult_skill_free owner={actor} src={actor}",
            "[00:00:01.130] BUFF_END uid=2",
            $"[00:00:01.140] BUFF_START uid=3 id=buff_{actor}_ult_skill_free owner=chr_0007_ikut src={actor}",
            $"[00:00:01.150] SKILL_CAST_START skill={actor}_normal_skill_ult owner={actor} inst=expired",
            $"[00:00:01.160] SKILL_CAST_START skill={actor}_attack3 owner={actor} inst=normal",
            $"[00:00:01.170] SKILL_CAST_START skill={actor}_attack5 owner={actor} inst=heavy",
            $"[00:00:01.180] ATB_UPDATE owner={actor} reason=AddValue delta=18 source={actor}_attack5_abilityrange",
            $"[00:00:01.190] SKILL_CAST_START skill={actor}_attack2_ult owner={actor} inst=ult2",
            $"[00:00:01.200] SKILL_CAST_START skill={actor}_attack3_ult owner={actor} inst=ult3",
            $"[00:00:01.210] ATB_UPDATE owner={actor} reason=AddValue delta=20 source={actor}_attack3_ult_abilityrange origSource={actor}_attack3_ult",
            "[00:00:01.220] HP_V2 #3 src=chr_0007_ikut atk=chr_0007_ikut tgt=eny_0001_test skill=chr_0007_ikut_combo_skill hit=40",
            $"[00:00:01.230] ATB_UPDATE owner={actor} reason=AddValue delta=9 source=chr_0007_ikut_combo_skill",
            "[00:00:01.240] HP_V2 #4 src=chr_0024_deepfin atk=chr_0024_deepfin tgt=eny_0001_test skill=chr_0024_deepfin_combo_skill hit=50",
            $"[00:00:01.250] ATB_UPDATE owner={actor} reason=AddValue delta=12 source=chr_0024_deepfin_combo_skill",
            $"[00:00:01.260] BUFF_START uid=4 id=buff_{actor}_ult_skill_free owner={actor} src={actor}",
            $"[00:00:01.260] SKILL_CAST_START skill=skill_9 owner={actor} inst=free2",
            end
        ];
        BattleIngestionStream stream = new(BattleIngestionResources.Load(files));
        stream.Accept(lines.Select((line, i) => (i + 1, line)));
        var analysis = BattleReportAnalysis.Load(files);
        var report = analysis.BuildHistorySnapshot(stream, new(2026, 12, 28), "")!;
        var totals = Energy(report, actor);
        check(totals.Get("heavy_execution") is EvidenceReal { Value: 38 } && totals.Get("recovered") is EvidenceReal { Value: 0 }
            && totals.Get("refunded") is EvidenceReal { Value: 0 }, "Both forms' finishers are heavy attacks, never personal gains or refunds");
        var heavy = TimelineSkills.Build(report).Where(b => b.Owner == actor && b.Category == "重击").Select(b => b.RawSkill);
        check(heavy.SequenceEqual([actor + "_attack5", actor + "_attack3_ult"]),
            "The third hit is a finisher only during the ultimate, not in the five-hit chain");
        check(Energy(report, "chr_0007_ikut").Get("recovered") is EvidenceReal { Value: 9 }
            && Energy(report, "chr_0024_deepfin").Get("recovered") is EvidenceReal { Value: 12 },
            "Combo gains stay with their sources even if both allies spend nothing");
        var waived = ((EvidenceArray)report.Get("casts")).Items.OfType<EvidenceObject>()
            .Where(c => c.Get("energy_cost_waived") is EvidenceBoolean { Value: true }).ToArray();
        check(waived.Length == 2 && waived.All(c => c.Get("skill_key") is EvidenceText { Value: "chr_0030_zhuangfy_normal_skill_ult" }),
            "The waiver belongs to the two matching display casts, including a same-tick numeric ID");
        var (series, events) = EnergyCurve.Build(report, EnergyObservations.Rules(files));
        var costs = events.Where(e => e.Kind == "spent").ToArray();
        check(totals.Get("spent") is EvidenceReal { Value: 200 } && costs is [{ Line: 6 }, { Line: 12 }],
            "Each matching free-use buff waives one cast, respecting owner, expiry, line order and numeric skill IDs");
        check(series.Segments.Count > 0 && costs is [{ Before: 200, After: 100 }, { Before: 100, After: 0 }],
            "The curve does not reapply the default cost for waived casts");
        var onlyFree = new BattleIngestionStream(BattleIngestionResources.Load(files));
        onlyFree.Accept(lines[..5].Append(end).Select((line, i) => (i + 1, line)));
        var input = BattleReportInput.Capture(onlyFree);
        var first = analysis.BuildSnapshot(input, "")!;
        check(Energy(first, actor).Get("spent") is EvidenceReal { Value: 0 } &&
            first.Get("energy_events") is EvidenceArray { Items.Count: 0 } &&
            input.Sources.Casts.Single().Get("energy_cost_waived") is EvidenceNull &&
            ((EvidenceArray)analysis.BuildReport(input, "")!.Get("casts")).Items.OfType<EvidenceObject>()
                .Single().Get("energy_cost_waived") is EvidenceNull,
            "A lone free cast has a known zero cost, without changing the input or the exported report");
        var live = LiveBattleEngine.Load(files, new(2026, 12, 28));
        var chunks = lines.Select(s => s + "\n").ToArray();
        var early = live.Snapshot(chunks[..7], summary: true)!;
        var final = live.Snapshot(chunks, summary: true)!;
        check(Energy(early, actor).Get("spent") is EvidenceReal { Value: 100 }
            && EvidenceJson.PythonEquals(totals, Energy(final, actor)), "An open buff waives only one use in incremental summaries");
    }
}
