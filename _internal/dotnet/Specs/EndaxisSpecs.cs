using System.Text.Json;
using System.Text.Json.Nodes;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Endaxis;
using EndfieldLogs.Runtime.History;

internal static class EndaxisSpecs
{
    internal static void Verify(Action<bool, string> check)
    {
        var source = (EvidenceObject)EvidenceJson.Parse("""
            {"battle":{"duration_ms":2010,"source_file_name":"private"},"loadout":[{"slot":0,"character_key":"chr_0005_chen",
            "weapon_inst_id":"private","equips":[{"item_id":"gear","inst_id":"private"}]}],
            "casts":[{"character_key":"chr_0005_chen","skill_key":"chr_0005_chen_combo_skill","ts_ms_from_start":-150}],
            "timeline_events":[{"event_type":"damage","value":10},{"event_type":"damage","value":30}]}
            """);
        var dto = JsonSerializer.SerializeToElement(EndaxisExport.Input(source), JsonSerializerOptions.Web);
        check(!dto.GetRawText().Contains("private") && dto.GetProperty("team")[0].GetProperty("gears")[0].GetString() == "gear",
            "endaxis export uses only public loadout identities");
        check(dto.GetProperty("casts").GetArrayLength() == 1 && dto.GetProperty("casts")[0].GetProperty("ms").GetInt32() == -150,
            "endaxis preserves preparation and never expands damage into actions");
        var rules = new AxisRules(new ResourceFiles(AppContext.BaseDirectory));
        var (document, _) = AxisWriter.Create(source, rules);
        var exported = AxisProject.Parse(document);
        var first = exported.Scenes.Single()["tracks"]![0]!;
        check(!document.Contains("private") && first["operator"].Str("operatorSlug") == "chen-qianyu"
            && first.Items("skillCasts").Single()["placement"].Int("startFrame") == -4, "endaxis export round trip with preparation");
        VerifyNative(rules, check);
        const string sample = """
            {"battle":{"duration_ms":2000,"total_damage":100},"participants":[{"character_key":"a","total_damage":100},{"character_key":"b"}],
             "atb_events":[{"character_key":"a","ts_ms_from_start":0}],
             "axis_sp":[{"time_ms":0,"value":200},{"time_ms":250,"value":100}],"axis_capacity":300,
             "axis_poise":[{"time":400,"value":250,"actor":"enemy","change":-50}],
             "casts":[{"axis_cast_id":"x","character_key":"a","ts_ms_from_start":50,"end_ms_from_start":180,"skill_key":"skill","category":"战技"},
                      {"axis_cast_id":"y","character_key":"a","ts_ms_from_start":200,"end_ms_from_start":300,"skill_key":"skill","category":"战技"}],
             "timeline_events":[{"event_type":"damage","event_key":"skill","axis_cast_id":"x","source_character_key":"a","value":100,
               "ts_ms_from_start":400,"rdps_basis_value":100,"rdps_contributions":[{"character_key":"a","value":80},{"character_key":"b","value":20}]}]}
            """;
        var report = AxisSnapshot.Read(sample);
        var observed = (EvidenceObject)EvidenceJson.Parse(sample.Replace("\"axis_sp\"", "\"unused\""));
        check(EnergyObservations.Control(report).Count == 0 && EnergyObservations.Control(observed).Count == 1,
            "only real ATB observations produce a control row");
        var blocks = TimelineSkills.Build(report);
        check(blocks.Count == 2 && blocks[0].Events.Count == 1 && blocks[1].Events.Count == 0,
            "endaxis delayed hits stay with their actual cast");
        var credits = DamageSeries.Build(report, "rdmg").Points.Last().Values;
        check(credits["a"] == 80 && credits["b"] == 20 && SkillComposition.Build(report).Count == 1,
            "endaxis ordinary allocation reused exactly once");
        check(EnergyObservations.Build(report).Capacity == 300 && EnemyObservations.Build(report).Tracks.Single().Peak == 250,
            "endaxis resource and poise observations");
        var rejected = false;
        try { AxisSnapshot.Read(sample.Replace("\"value\":80", "\"value\":79")); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "endaxis rejects incomplete contribution totals");
    }
    private static void VerifyNative(AxisRules rules, Action<bool, string> check)
    {
        static object Track(string id, string slug, string key, int delay)
        {
            var groups = new[] { "battleSkill", "basicAttack", "comboSkill", "ultimate" };
            var suffixes = new[] { "normal_skill", "attack1", "combo_skill", "ultimate_skill" };
            return new
            {
                id, @operator = new { operatorSlug = slug, level = 90, trustLevel = 4 },
                skillCasts = groups.Select((group, i) => new
                {
                    id = id + i,
                    source = new { kind = "operatorSkill", skillGroupKey = group, skillKey = key + "_" + suffixes[i] },
                    placement = new { startFrame = delay + 68 * i }
                })
            };
        }
        var scene = new
        {
            id = "s1", name = "双人轴", battle = new { durationFrames = 300, prepFrames = 150 },
            level = new { kind = "singleEnemy" },
            tracks = new object?[] { Track("t0", "perlica", "chr_0004_pelica", 0),
                Track("t1", "chen-qianyu", "chr_0005_chen", 28), null, null }
        };
        var text = JsonSerializer.Serialize(new { kind = "EndaxisProject", schemaVersion = 4, fps = 30,
            activeScenarioId = "s1", scenarios = new[] { scene } });
        var doc = AxisProject.Parse(text);
        var spec = doc.Scenes.Single();
        var result = new AxisSimulation(spec, rules, default).Run().Snapshot!;
        check(result.Get("atb_events") is EvidenceNull && EnergyObservations.Control(result).Count == 0,
            "endaxis simulated switches are not observations");
        var hits = EndaxisExport.Rows(result.Get("timeline_events")).Where(h => EndaxisExport.Text(h, "event_type") == "damage").ToArray();
        // 独立参考模拟的逐击结果，包含延迟投射物、导电、击飞和交叠终结技。
        int[] frames = [13, 41, 79, 104, 107, 163, 181, 181, 290, 295, 300];
        double[] amounts = [1447.9006413261, 1369.0905433919, 206.325841389, 82.866006574, 82.866006574,
            729.741921481, 530.504203575, 972.774859778, 291.832457934, 291.832457934, 291.832457934];
        check(hits.Length == frames.Length && hits.Select((h, i) => EndaxisExport.Number(h, "frame") == frames[i]
            && Math.Abs(EndaxisExport.Number(h, "value")!.Value - amounts[i]) < 1e-6).All(x => x), "endaxis native paired hit order and amounts");
        var summary = BattleEvidence.Summary(hits);
        check(summary.Covered == 11 && Math.Abs(summary.Allocated - 6297.567397889646) < 1e-6, "endaxis contribution conservation");
        check(summary.Contributions.All(c => c.Resource == null && c.Attacker + c.Support is { } sum && Math.Abs(sum - c.Value) < 1e-6)
            && EndaxisExport.Rows(result.Get("participants")).All(p => BattleEvidence.Sources(p) is { } s &&
                Math.Abs(s.Attacker + s.Support - EndaxisExport.Number(p, "total_rd")!.Value) < 1e-6),
            "Endaxis reports ordinary attacker and support shares without experimental sources");
        var skills = TimelineSkills.Build(result);
        var owner = "chr_0005_chen";
        var lanes = TimelineSkills.Resolve(TimelineSkills.Options(skills, owner), owner, null);
        check(lanes.Count == 2 && lanes[0].Name == "战技" && lanes[1].Name == "连携 / 终结",
            "endaxis follows the standard trace timeline layout");
        var finisher = spec.DeepClone().AsObject();
        finisher["tracks"] = JsonNode.Parse("""
            [{"id":"solo","operator":{"operatorSlug":"mifu"},"skillCasts":[
              {"id":"f","source":{"kind":"operatorSkill","skillGroupKey":"finisher","skillKey":"chr_0031_mifu_powerattack"},
               "placement":{"startFrame":0}}]},null,null,null]
            """);
        finisher["battle"]!["resourceRules"] = JsonNode.Parse("""{"initialSp":0,"spRecoveryPerSecond":0}""");
        var execution = new AxisSimulation(finisher, rules, default).Run().Snapshot!;
        var scale = EndaxisExport.Rows(execution.Get("timeline_events"))
            .Sum(e => EndaxisExport.Number(e.Get("axis_calculation") as EvidenceObject, "skillMultiplier") ?? 0);
        check(Math.Abs(scale - 900) < 1e-6 && EndaxisExport.Number(EndaxisExport.Rows(execution.Get("energy_events")).Single(), "amount") == 100,
            "endaxis multi-hit finisher apportions its multiplier and recovers SP once");
        var attacks = finisher["tracks"]![0]!["skillCasts"]!.AsArray();
        attacks.Add(JsonNode.Parse("""
            {"id":"h","source":{"kind":"operatorSkill","skillGroupKey":"basicAttack","skillKey":"chr_0031_mifu_attack4"},
             "placement":{"startFrame":120}}
            """));
        var strikes = new AxisSimulation(finisher, rules, default).Run().Snapshot!;
        var changes = EndaxisExport.Rows(strikes.Get("energy_events")).ToArray();
        var totals = (EvidenceObject)EndaxisExport.Rows(strikes.Get("participants")).Single().Get("energy");
        check(changes.Length == 2 && changes.All(c => EndaxisExport.Text(c, "kind") == "heavy_execution")
            && EndaxisExport.Number(totals, "heavy_execution") == 128 && EndaxisExport.Number(totals, "recovered") == 0
            && EndaxisExport.Number(totals, "refunded") == 0, "Finisher and heavy gains never count towards personal recovery");
        var range = spec.DeepClone().AsObject();
        range["tracks"] = JsonNode.Parse("""
            [{"id":"chen","operator":{"operatorSlug":"chen-qianyu"},"skillCasts":[
              {"id":"a","source":{"kind":"operatorSkill","skillGroupKey":"battleSkill","skillKey":"chr_0005_chen_normal_skill"},
               "placement":{"startFrame":0}}]},null,null,null]
            """);
        EvidenceObject RunFrom(int start)
        {
            range["battle"]!["simulationRange"] = new JsonObject { ["startFrame"] = start, ["endFrame"] = 200 };
            return new AxisSimulation(range, rules, default).Run().Snapshot!;
        }
        var complete = RunFrom(0);
        var sliced = RunFrom(90);
        static double? At(EvidenceObject report, string track, double time) => EndaxisExport.Number(
            EndaxisExport.Rows(report.Get(track)).Last(p => EndaxisExport.Number(p, track == "axis_sp" ? "time_ms" : "time") <= time), "value");
        check(At(complete, "axis_sp", 3000) == At(sliced, "axis_sp", 0)
            && Math.Abs(At(sliced, "axis_sp", 0)!.Value - 120) < 1e-6
            && At(sliced, "axis_poise", 0) == 290 && At(complete, "axis_poise", 3000) == At(sliced, "axis_poise", 0),
            "Statistics start preserves regeneration and stagger from previous frames");
        static double? Spent(EvidenceObject report) => EndaxisExport.Number(
            EndaxisExport.Rows(report.Get("participants")).Single().Get("energy") as EvidenceObject, "spent");
        check(Spent(complete) == 100 && Spent(sliced) == 0 && !EndaxisExport.Rows(sliced.Get("energy_events")).Any(),
            "Pre-range casts affect balances but do not contribute to range totals");
        spec["battle"]!["random"] = new JsonObject { ["mode"] = "sampled", ["globalSeed"] = 2026 };
        EvidenceObject Sample() => new AxisSimulation(spec, rules, default).Run().Snapshot!;
        var first = Sample();
        check(EvidenceJson.PythonEquals(first, Sample()) && !EvidenceJson.PythonEquals(first, result), "endaxis seeded runs isolated");
        bool rejected = false;
        try { AxisProject.Parse(text.Replace("EndaxisProject", "trace")); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "endaxis rejects incompatible documents");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var canceled = false;
        try { new AxisSimulation(spec, rules, cts.Token).Run(); }
        catch (OperationCanceledException) { canceled = true; }
        check(canceled, "endaxis native cancellation");
    }
}
