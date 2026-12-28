using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Endaxis;

internal static class EnergyCapacitySpecs
{
    internal static void Run(Action<bool, string> check, ResourceFiles files)
    {
        var rules = EnergyObservations.Rules(files);
        EnergySeries Series(string stage, int value) => EnergyObservations.Build((EvidenceObject)EvidenceJson.Parse($$$"""
            {"battle":{"duration_ms":3000,"dungeon_context_id":"{{{stage}}}"},
             "atb_events":[{"ts_ms_from_start":0,"value":{{{value}}},"recovery_speed":10}]}
            """), rules);
        var testRules = (EvidenceObject)EvidenceJson.Parse("""{"skills":{"test_normal_skill":{"cost":100}}}""");
        var corrected = (EvidenceObject)EvidenceJson.Parse("""
            {"battle":{"duration_ms":4000},"atb_events":[{"ts_ms_from_start":0,"value":200,"recovery_speed":0},
             {"ts_ms_from_start":1000,"line_no":4,"value":160,"reason":"SyncCurValue"}],
             "energy_events":[{"kind":"spent","amount":100,"ts_ms_from_start":1000,"line_no":3}],
             "casts":[{"skill_key":"test_normal_skill","ts_ms_from_start":1000}]}
            """);
        var (curve, steps) = EnergyCurve.Build(corrected, testRules);
        check(EnergyObservations.At(curve, 1500).Value == 160 && steps.Single().Delta == -100 &&
            EnergyObservations.At(EnergyObservations.Build(corrected, testRules), 1500).Value == 160,
            "A later measurement at the same timestamp corrects the estimate without rewriting the cost");
        var preparation = (EvidenceObject)EvidenceJson.Parse("""
            {"battle":{"duration_ms":4000},"atb_events":[{"ts_ms_from_start":-1000,"value":200,"recovery_speed":0}],
             "energy_events":[{"kind":"spent","amount":100,"ts_ms_from_start":2000,"line_no":3}],
             "casts":[{"skill_key":"test_normal_skill","ts_ms_from_start":-500},
                      {"skill_key":"test_normal_skill","ts_ms_from_start":2000}]}
            """);
        var (prepared, _) = EnergyCurve.Build(preparation, testRules);
        check(EnergyObservations.At(prepared, 1000).Value == 100 && EnergyObservations.At(prepared, 2500).Value == 0,
            "A later attributed expense preserves pre-battle costs, each deducted once");
        var ordinary = Series("", 290);
        check(ordinary.Capacity == 300 && EnergyObservations.At(ordinary, 2500).Value == 300, "Ordinary cap bounds inferred recovery");
        foreach (var suffix in new[] { "", "_s", "_ex" })
        {
            var special = Series("indie_battletower016" + suffix, 680);
            check(special.Capacity == 700 && EnergyObservations.At(special, 2500).Value == 700,
                "Yinglong stage uses the AKEData upper bound " + suffix);
        }
        foreach (var suffix in new[] { "", "_s" })
        {
            var wrath = Series("indie_hard032" + suffix, 390);
            check(wrath.Capacity == 400 && EnergyObservations.At(wrath, 2500).Value == 400,
                "Fixed 400-point limit from the stage description " + suffix);
            var storm = Series("indie_hard028" + suffix, 990);
            check(storm.Capacity == 1000 && EnergyObservations.At(storm, 2500).Value == 1000,
                "An observed recovery speed takes precedence over the stage fallback " + suffix);
            foreach (var stage in new[] { "indie_hard028", "indie_hard023", "indie_hard032" })
            {
                var series = EnergyObservations.Build((EvidenceObject)EvidenceJson.Parse($$$"""
                    {"battle":{"duration_ms":3000,"dungeon_context_id":"{{{stage + suffix}}}"},
                     "atb_events":[{"ts_ms_from_start":0,"value":200}]}
                    """), rules);
                check(EnergyObservations.At(series, 2500).Value == (stage == "indie_hard032" ? (double?)null : 200),
                    "Only unconditional recovery stops are inferred " + stage + suffix);
            }
        }
        AxisRules axis = new(files);
        foreach (var (id, cap, initial, regen, finisher) in new[] {
            ("other", 300, 200, 8d, 100),
            ("indie_hard032", 400, 200, 8d, 100), ("indie_hard032_s", 400, 200, 8d, 100),
            ("indie_hard028", 1000, 1000, 0d, 100), ("indie_hard028_s", 1000, 1000, 0d, 0),
            ("indie_hard023", 300, 200, 0d, 100), ("indie_hard023_s", 300, 200, 0d, 100),
            ("indie_battletower016", 700, 700, 4d, 100), ("indie_battletower016_s", 700, 700, 4d, 100),
            ("indie_battletower016_ex", 700, 700, 4d, 100),
            ("indie_battletower021", 300, 200, 5.6, 100), ("indie_battletower021_s", 300, 200, 5.6, 100),
            ("indie_battletower021_ex", 300, 200, 5.6, 100) })
        {
            var report = (EvidenceObject)EvidenceJson.Parse($$$"""
                {"battle":{"duration_ms":3000,"dungeon_context_id":"{{{id}}}"},
                 "casts":[{"character_key":"chr_0005_chen","skill_key":"chr_0005_chen_normal_skill","ts_ms_from_start":1000}]}
                """);
            var (document, _) = AxisWriter.Create(report, axis);
            var scene = AxisProject.Parse(document).Scenes.Single();
            var sp = scene["battle"]!["resourceRules"]!;
            check(sp["maxSp"]!.GetValue<double>() == cap && sp["initialSp"]!.GetValue<double>() == initial
                && Math.Abs(sp["spRecoveryPerSecond"]!.GetValue<double>() - regen) < 1e-8
                && scene["level"]!["enemy"]!["enemy"]!["editable"]!["stagger"]!["finisherSpRecovery"]!.GetValue<double>() == finisher,
                "Exported project carries fixed SP settings for " + id);
        }
        var higher = Series("other", 340);
        check(higher.Capacity == null && higher.InitialValue == 340 && EnergyObservations.At(higher, 1000).Value == 350
            && Series("indie_battletower016", 720).Capacity == null,
            "A conflicting observation overrides the rule without equating peak and capacity");
    }
}
