using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Realtime;

internal static class TeamEnergySpecs
{
    public static void Run(Action<bool, string> check, ResourceFiles files)
    {
        files = new ResourceFiles(files.PathFor("energy-fixture"));
        Directory.CreateDirectory(files.PathFor("data/local_tables"));
        File.WriteAllText(files.PathFor("data/local_tables/NumIdStrTable.json"), """
            {"skill_id":{"dic":{"1":"chr_0031_mifu_attack3","2":"chr_0031_mifu_attack4",
                "3":"chr_0029_pograni_attack4","4":"chr_0029_pograni_attack5"}}}
            """);
        var directory = files.PathFor("data/local_semantics");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "team_energy_rules.json"), """
            {"skills":{"chr_0031_mifu_normalskill_1":{"cost":100},"chr_0031_mifu_normalskill_2":{"cost":50}}}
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
        static EvidenceObject Energy(EvidenceObject snapshot, string actor) => (EvidenceObject)((EvidenceArray)snapshot.Get("participants"))
            .Items.OfType<EvidenceObject>().Single(row => row.Get("character_key") is EvidenceText key && key.Value == actor).Get("energy");
        var a = Energy(full, "chr_0031_mifu"); var b = Energy(full, "chr_0029_pograni");
        check(a.Get("spent") is EvidenceReal { Value: 150 } && a.Get("refunded") is EvidenceReal { Value: 50 }
            && a.Get("recovered") is EvidenceReal { Value: 0 }, "ATB costs follow the stage, exclude prebattle casts, and refunds require observed gains");
        check(a.Get("heavy_execution") is EvidenceReal { Value: 78 } && b.Get("heavy_execution") is EvidenceReal { Value: 70 },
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
        live.Reset();
        check(Energy(live.Snapshot(chunks[..7], summary: true)!, "chr_0029_pograni").Get("recovered") is EvidenceReal { Value: 35 },
            "A new battle discards the last battle's ATB gains");
        var events = ((EvidenceArray)full.Get("energy_events")).Items.Cast<EvidenceObject>().ToArray();
        check(events.Count(row => row.Get("kind") is EvidenceText { Value: "heavy_execution" }) == 4,
            "Each heavy or execution gain keeps its own time and source");
        check(events.Length == 9 && events[1].Get("ts_ms_from_start") is EvidenceInteger { Value: var time } && time == 120
            && events[1].Get("kind") is EvidenceText { Value: "refunded" } && events[2].Get("kind") is EvidenceText { Value: "recovered" },
            "Concurrent ATB evidence preserves line order and uses scaled official time");
    }
}
