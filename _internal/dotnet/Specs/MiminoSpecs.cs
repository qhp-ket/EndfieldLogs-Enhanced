using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Runtime.History;

internal static class MiminoSpecs
{
    private const string Actor = "chr_0039_mimino";

    internal static void Run(Action<bool, string> check, ResourceFiles files, ResourceFiles installed)
    {
        var skills = new SkillResourceCatalog(files);
        var characters = new CharacterResourceCatalog(files);
        var identity = skills.CreateIdentityCatalog();
        var names = new DisplayNameCatalog(files, characters, identity);
        var profiles = new SkillProfileCatalog(files, characters, identity);
        check(characters.Name(Actor) == "米米诺" && TimelineSkills.CharacterName(Actor) == "米米诺"
            && files.ReadRelative($"data/akedata/character/items/{Actor}.json") is EvidenceObject item
            && item.Get("potentials") is EvidenceArray { Items.Count: 5 }, "Mimino identity and potentials");
        foreach (var (id, name, category, group) in new[] {
            ("4118", "近身距离战术", "普攻", 0), ("3925", "抗敌突击战术", "战技", 1),
            ("4024", "抗敌突击战术", "战技", 1), ("4355", "抗敌突击战术", "战技", 1),
            ("4011", "逐次集中射击", "连携", 3), ("4016", "直接瞄准射击", "大招", 2) })
        {
            var key = skills.Skills[id];
            var label = TimelineSkills.Label(key);
            check(names.Skill("skill_" + id) == name && label.Category == category && label.Name.StartsWith(name, StringComparison.Ordinal)
                && profiles.ForHit(key)?.Group == group, "Mimino timeline and numeric skill " + id);
        }
        var damage = new SkillDamageUnits(skills, new(files));
        check(HitDamageClassification.Element(damage.For("skill_4354"), 11, 0) == "physical"
            && HitDamageClassification.Element(damage.For("skill_4125"), 0, 0) == "cryst"
            && HitDamageClassification.Element(damage.For("skill_4128"), 1, 0) is null
            && HitDamageClassification.Element(damage.For("skill_4128"), 1, 1) == "physical"
            && HitDamageClassification.Element(damage.For("skill_4354"), 10, 0) is null
            && damage.For(Actor + "_normal_skill_unknown").Count == 0,
            "Only reviewed HP actions resolve, excluding poise, wrong actions and lookalikes");
        foreach (var path in new[] { "data/local_semantics/team_energy_rules.json", "data/local_semantics/skill_frame_rules.json",
            "data/packet_semantics/rdps_semantics_registry.json", "data/game_resource_snapshot.json" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(files.PathFor(path))!);
            File.Copy(installed.PathFor(path), files.PathFor(path));
        }
        var resources = BattleIngestionResources.Load(files);
        var analysis = BattleReportAnalysis.Load(files);
        const string trace = """
            [00:00:01.000] OFFICIAL_TIMER_START gameId=challenge source=SC_GAME_MECHANICS_SYNC_CHALLENGE_START challengeStartTs=7
            [00:00:01.050] SKILL_CAST_START skill=skill_3925 owner=chr_0039_mimino inst=a
            [00:00:01.100] HP_V2 #1 hit=10 skill=chr_0039_mimino_attack1_projhit actionId=0 damageUnitIndex=0 src=chr_0039_mimino atk=chr_0039_mimino tgt=eny_0051_rodin atkId=1002 tgtId=3001
            [00:00:01.150] ATB_UPDATE owner=chr_0005_chen reason=AddValue delta=50 source=skill_3925
            [00:00:01.250] SKILL_CAST_START skill=skill_4024 owner=chr_0039_mimino inst=b
            [00:00:01.300] BUFF_START #1 id="1085" uid=9001 owner=chr_0005_chen src=chr_0039_mimino ownerId=1001 srcId=1002 dur=10
            [00:00:01.300] BB[9001]: rate=0.1
            [00:00:01.301] BUFF_START #2 id="5715" uid=9002 owner=eny_0051_rodin src=chr_0039_mimino ownerId=3001 srcId=1002 dur=10
            [00:00:01.301] BB[9002]: rate=0.2
            [00:00:01.302] BUFF_ENABLE {"schemaVersion":1,"buffUid":"9002","ownerId":"3001","enabled":true,"operationSeq":1}
            [00:00:01.400] HP_V2 #2 hit=132 skill="chr_0005_chen_normal_skill" actionId=49 damageUnitIndex=0 src=chr_0005_chen atk=chr_0005_chen tgt=eny_0051_rodin atkId=1001 tgtId=3001
            [00:00:01.500] OFFICIAL_TIMER_END gameId=challenge source=SC_GAME_MECHANICS_SYNC_CHALLENGE_END elapsedMs=500
            """;
        EvidenceObject Analyze(string text)
        {
            BattleIngestionStream stream = new(resources);
            stream.Accept(text.Split('\n').Select((line, i) => (i + 1, line.TrimEnd('\r'))));
            return analysis.BuildHistorySnapshot(stream, new(2026, 12, 20), "")!;
        }
        static EvidenceObject ActorRow(EvidenceObject report) => ((EvidenceArray)report.Get("participants")).Items
            .OfType<EvidenceObject>().Single(row => row.Get("character_key") is EvidenceText { Value: Actor });
        static double Total(EvidenceObject report) => ((EvidenceReal)ActorRow(report).Get("total_rd")).Value;
        var probe = new BattleIngestionStream(resources);
        var line = trace.Split('\n')[2].TrimEnd('\r');
        probe.Accept(1, line);
        probe.Accept(2, line.Replace("#1", "#2").Replace("src=chr_0039_mimino atk=chr_0039_mimino", "src=chr_0005_chen atk=chr_0005_chen"));
        var exact = HitReportEvidence.Project(probe.Hits.Hits[0]);
        check(MiminoDamage.Matches(exact) && new AttackDependenceClassifier(damage).Classify(exact).Kind == AttackDependence.Linear
            && probe.Hits.Hits[1].Element is null, "AKEData unit evidence requires the exact owner and retains its own origin");
        var full = Analyze(trace);
        check(ActorRow(full).Get("energy") is EvidenceObject energy && energy.Get("spent") is EvidenceReal { Value: 150 }
            && energy.Get("refunded") is EvidenceReal { Value: 50 } && energy.Get("recovered") is EvidenceReal { Value: 0 },
            "Separate costs, only observed first-stage gains are refunds");
        check(Math.Abs(Total(full) - 42) < 1e-8 && full.Get("rdps_preflight") is EvidenceObject preflight
            && preflight.Get("ok") is EvidenceBoolean { Value: true }, "Mimino gets 10 direct and 32 from 10% amp plus 20% fragile");
        var foreign = Analyze(trace.Replace("src=chr_0039_mimino ownerId", "src=chr_0035_liino ownerId"));
        check(((EvidenceArray)foreign.Get("participants")).Items.OfType<EvidenceObject>()
            .Any(row => row.Get("character_key") is EvidenceText { Value: "chr_0005_chen" }
                && row.Get("total_rd") is EvidenceReal { Value: 132 }), "An unrelated provider cannot use Mimino's approvals");
        check(Total(Analyze(trace.Replace("chr_0005_chen", "chr_0040_sweetpie").Replace("actionId=49", "actionId=40"))) == 10,
            "Physical effects cannot take credit for Kay's natural damage");
        check(Total(Analyze(trace.Replace("rate=", "unused="))) == 10, "Missing observed rates cannot use skill defaults");
        check(Math.Abs(Total(Analyze(trace.Replace("\"enabled\":true", "\"enabled\":false"))) - 22) < 1e-8,
            "Inactive high-priority vulnerability is excluded");
    }
}
