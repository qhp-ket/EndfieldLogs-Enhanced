using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    internal static void LegacyResourceTiming(Action<bool, string> check, ResourceFiles files)
    {
        var stream = new BattleIngestionStream(BattleIngestionResources.Load(files, trackResources:true));
        stream.Accept(1, "[00:00:01.000] GAME_CLOCK_TICK source=CS_BATTLE_OP tickMs=22 seq=1");
        stream.Accept(2, $"[00:00:01.001] BUFF_START uid=27 id={Guard} owner=eny_0001_test src=chr_0001_test ownerId=8 srcId=1");
        stream.Accept(3, "[00:00:05.200] GAME_CLOCK_TICK source=CS_BATTLE_OP tickMs=42 seq=2");
        stream.Accept(4, $"[00:00:05.200] BUFF_END uid=27 id={Guard}");
        stream.Accept(5, "[00:00:05.500] HP_V2 #1 src=chr_0001_test atk=chr_0001_test tgt=eny_0001_test skill=skill hit=10 packetSeq=3 clientTick=43");
        stream.Accept(6, "[00:00:07.000] GAME_TIMER_RESET source=CAPTURE_SESSION_START");
        stream.Accept(7, "[00:00:07.010] GAME_CLOCK_TICK source=CS_BATTLE_OP tickMs=3 seq=1");
        stream.Accept(8, $"[00:00:07.011] BUFF_START uid=27 id={Guard} owner=eny_0001_test src=chr_0001_test");
        check(stream.ResourceSignals!.Stamps() is [{ Line:2, Tick:22 }, { Line:4, Tick:42 },
            { Line:5, Tick:43, Operation:3 }, { Line:8, Session:2, Tick:3 }],
            "Text BUFFs inherit the game tick. Explicit damage clocks and capture session boundaries take priority");
    }

    private static void ResourceTiming(Action<bool, string> check)
    {
        var ordinary = Ordinary(Hit(Crush));
        var signals = new ResourceSignals();
        void Add(int line, long operation, long? tick, string type, string template, int captured, string session = "s") =>
            signals.Observe(line, new(line, captured, type, Obj($$"""{"template":"{{template}}"}"""),
                Obj($$"""{"session_id":"{{session}}","operation_seq":{{operation}}}"""), tick));
        Add(1, 11, 0, "buff_apply", Guard, 10);
        Add(4, 12, 100, "buff_end", Guard, 20);
        Add(6, 13, 100, "buff_start", Crush, 80);
        Add(12, 14, 101, "damage", "", 100);
        var stamps = signals.Stamps();
        var rows = new[] {
            Row(Guard, Provider, 1, 10, uid:"1", end:20, extra:""" "end_line_no":4, "raw_duration_ms":20000, """),
            Row(Crush, "chr_admin", 6, 80, uid:"77", bb:"""{"count":1}""")
        };
        var result = ResourceAllocation.Apply(ordinary, rows, stamps: stamps);
        check(stamps.Length == 4 && result.Totals.GetValueOrDefault(Provider) == 50000 &&
            result.Totals["chr_support"] == 28000 && ReferenceEquals(ResourceAllocation.Apply(ordinary, rows), ordinary),
            "A game tick can span packets. Tick zero is valid, old evidence without a clock keeps its original timing");

        var together = new[] { rows[0], Row(Crush, "chr_admin", 6, 20, uid:"77", bb:"""{"count":1}""") };
        ResourceStamp[] separate = [.. stamps];
        separate[2] = separate[2] with { Tick = 101 };
        check(ReferenceEquals(ResourceAllocation.Apply(ordinary, together, stamps: separate), ordinary),
            "One packet cannot join a spent guard with a crush on another game tick");
        ResourceStamp[] nextSession = [.. stamps];
        nextSession[3] = new(12, 2, 1, 100);
        check(ReferenceEquals(ResourceAllocation.Apply(ordinary, rows, stamps: nextSession), ordinary),
            "A new game session cannot reuse the preceding session's instance IDs");
        var pending = Row(Guard, Provider, 14, 100, uid:"1");
        ResourceStamp[] reordered = [new(6, 1, 22, 200), new(12, 1, 23, 200), new(14, 1, 21, 200)];
        check(ResourceAllocation.Apply(ordinary, [rows[1], pending], stamps: reordered).Totals.GetValueOrDefault(Provider) == 50000,
            "Operation order wins over recording order and the original hit identity stays unchanged");
        reordered[2] = new(14, 1, 23, 200);
        check(ReferenceEquals(ResourceAllocation.Apply(ordinary, [rows[1], pending], stamps: reordered), ordinary),
            "Details in a single operation retain their evidence order");

        var prior = new ResourceSignals();
        prior.Observe(1, new(1, 100, "clock_tick", Obj("""{"source":"CS_BATTLE_OP","tick_ms":230}"""),
            Obj("""{"session_id":"test","operation_seq":5}""")));
        prior.Observe(2, new(2, 400, "damage", Obj("{}"), Obj("""{"session_id":"test","operation_seq":5}""")));
        check(prior.Stamps() is [{ Tick:230, Operation:5 }], "The matching operation supplies a missing client tick");
        prior.Observe(3, new(3, 800, "damage", Obj("{}"), Obj("""{"session_id":"test","operation_seq":6}""")));
        check(prior.Stamps()[1].Tick == 230, "The game clock marker covers later operations of the same frame");
        var noTick = new ResourceSignals();
        foreach (var n in new[] { 1, 2 })
            noTick.Observe(n, new(n, n * 1000, "damage", Obj("{}"), Obj("""{"session_id":"legacy","operation_seq":7}""")));
        check(noTick.Stamps()[0].Tick == noTick.Stamps()[1].Tick,
            "Multiple details of a clockless operation cannot acquire different times from the network");

        var evidence = new ResourceEvidence(ordinary, new(ordinary.Hits, false), rows, [], stamps);
        var report = Obj("""
            {"timeline_events":[{"_credit_index":0,"source_character_key":"chr_admin","target_actor_id":"8",
              "rdps_contributions":[{"character_key":"chr_admin","rdmg_sources":{"attacker":100000}},
                {"character_key":"chr_support","rdmg_sources":{"support":28000}}]}],
             "participants":[{"character_key":"chr_admin","total_rd":100000},{"character_key":"chr_support","total_rd":28000}]}
            """);
        var cache = HistoryResourceEvidence.Capture(report, evidence);
        var restored = HistoryResourceEvidence.Read(report, cache, default).Evidence;
        check(restored.Stamps!.SequenceEqual(stamps) && Number(restored.Records[0],"raw_duration_ms") == 20000 &&
            restored.Calculate(new()).Totals[Provider] == evidence.Summary(new(), out _).Totals[Provider] &&
            restored.Calculate(new(AttackerPercent: 30)).Totals[Provider] == 70000,
            "Changing settings after history restoration reuses the same operation and tick evidence as live summaries");
        var combined = new ResourceWeights { Views = AttributionViews.Combined };
        var nested = restored.Calculate(combined);
        check(nested.Totals["chr_admin"] == 57000 && nested.Totals[Provider] == 57000
            && nested.Totals["chr_support"] == 14000 && restored.Summary(combined, out _).Totals[Provider] == 57000,
            "Crush first receives half of 28000 amplification, then splits its 114000 base with guard providers");
        var preview = restored.Calculate(new()).Attach(Obj($$"""
            {"battle":{"duration_ms":2000},"participants":[
            {"character_key":"chr_unused","total_damage":0,"total_rd":0},
            {"character_key":"{{Provider}}","total_damage":0,"total_rd":0}]}
            """));
        var players = ((EvidenceArray)preview.Get("resource_participants")).Items;
        check(((EvidenceObject)players[0]).Get("rdmg_sources") is EvidenceNull &&
              Number(((EvidenceObject)players[1]).Get("rdmg_sources") as EvidenceObject,"resource") == 50000,
            "A roster placeholder stays unclassified, but a non-attacking provider still receives resource credit");
    }
}
