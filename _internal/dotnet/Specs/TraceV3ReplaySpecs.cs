using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Tracing;

internal static partial class TraceV3Specs
{
    private static void Reconnect(Action<bool, string> check)
    {
        var empty = Obj("{}");
        TraceEvent Hit(int line, string session, int op, int hit, string target, int value = -100) =>
            new(line, 10000 + line * 100, "damage", Obj($$$$"""
                {"hit_seq":{{{{hit}}}},"actors":{"attacker_id":"1","attacker":"chr_0001_test","target_id":"2","target":"{{{{target}}}}"},
                 "action":{"action_id":7,"skill":"chr_0001_test_normal_skill"},"amounts":{"value":{{{{value}}}},"current_hp":900},
                 "blackboards":{"dynamic":[],"calculation":[]},"evidence":{"presence":{}}}
                """), Obj($$"""{"operation_seq":{{op}},"session_id":"{{session}}","detail_index":0,"generation":1}"""), op * 10);
        const string enemy = "eny_0001_test";
        TraceEvent[] sample =
        [
            new(1,10000,"official_timer",Obj("""{"phase":"start","source":"synthetic","game_id":"stage","challenge_start_ts":12}"""),empty),
            Hit(2,"a",15,5,enemy), Hit(3,"a",16,6,enemy),
            new(4,10300,"official_timer",Obj("""{"phase":"missing","boundary":"CAPTURE_SESSION_LOST","game_id":"stage"}"""),empty),
            new(5,10400,"battle_timer",Obj("""{"phase":"reset","source":"CAPTURE_SESSION_START"}"""),empty),
            Hit(6,"b",15,1,"id_2"), Hit(7,"b",16,2,"id_2"), Hit(8,"b",17,3,"id_2"),
            new(9,10900,"official_timer",Obj("""{"phase":"end","source":"synthetic","game_id":"stage","pass_time":900,"is_pass":true}"""),empty),
        ];
        var unique = CaptureReplay.Events(sample).ToArray();
        check(unique.Select(item => item.Sequence).SequenceEqual([1L,2,3,8,9]) &&
            unique[3].Data.Get("hit_seq").Equals(new EvidenceInteger(7)) &&
            unique[3].Source.Get("operation_seq").Equals(new EvidenceInteger(17)) &&
            unique[3].Source.Get("session_id") is EvidenceText { Value: "b" } &&
            ((EvidenceObject)unique[3].Data.Get("actors")).Get("target") is EvidenceText { Value: enemy },
            "A matching operation suffix rejoins the observed target, without repeating hits or changing protocol identity");
        check(((EvidenceObject)sample[7].Data.Get("actors")).Get("target") is EvidenceText { Value: "id_2" },
            "The captured event stays unchanged");
        foreach (var replacement in new[]
        {
            Hit(7,"b",16,2,"id_2",-101), Hit(7,"b",16,2,"eny_0002_other"),
            sample[6] with { ClientTickMs = 166 }, Hit(8,"b",19,3,"id_2"),
            sample[7] with { ClientTickMs = 1 }, sample[6] with { Source = Obj("""{"session_id":"b","detail_index":1,"operation_seq":16,"generation":1}""") }
        })
        {
            var changed = sample.ToArray();
            changed[replacement.Sequence - 1] = replacement;
            check(CaptureReplay.Events(changed).SequenceEqual(changed), "Unverified or conflicting reconnect evidence is never suppressed");
        }
        var sameSession = sample.Select(row => row.Type == "damage" && row.Sequence >= 6
            ? Hit((int)row.Sequence,"a",(int)row.Sequence + 9,(int)row.Sequence - 5,enemy) : row).ToArray();
        check(CaptureReplay.Events(sameSession).SequenceEqual(sameSession) &&
            CaptureReplay.Events(sample[..7]).SequenceEqual(sample[..7]),
            "A repeated action inside one session and an unfinished overlap both retain every observation");
        var remap = new TraceEvent(10,11000,"actor_mapping",Obj("""{"entity_id":"2","template":"eny_0002_other"}"""),empty);
        var after = CaptureReplay.Events(sample.Append(remap).Append(Hit(11,"b",18,4,"id_2"))).Last();
        check(((EvidenceObject)after.Data.Get("actors")).Get("target") is EvidenceText { Value: "id_2" },
            "A new entity mapping expires the inherited label");

        TraceEvent Cast(int op, string session, string skill, string actor = "1", string instance = "33") =>
            new(op, 10000 + op * 10, "skill_cast", Obj($$"""
                {"owner_id":"{{actor}}","owner":"chr_0001_test","skill_inst_id":"{{instance}}","phase":"start","skill":{{skill}}}
                """), Obj($$"""{"operation_seq":{{op}},"session_id":"{{session}}"}"""), op * 10);
        var named = Cast(12, "a", "\"chr_0001_test_combo_skill\"");
        var unnamed = Cast(18, "b", "null");
        var continued = new[] { named }.Concat(sample[1..8]).ToArray();
        var recovered = CaptureReplay.Events(continued.Append(unnamed).Append(Cast(19,"b","null"))).TakeLast(2).ToArray();
        check(recovered.All(x => x.Data.Get("skill").Equals(named.Data.Get("skill")) &&
                x.Data.Get("skill_resolution") is EvidenceText { Value: "prior_connection_cast" }) &&
            recovered[0].CapturedAtMs == unnamed.CapturedAtMs && unnamed.Data.Get("skill") is EvidenceNull,
            "A confirmed rejoin can recover repeated casts by the same actor and skill instance outside the overlap");
        foreach (var other in new[] { Cast(18,"b","null","9"), Cast(18,"b","null",instance:"34"),
            unnamed with { Data = Obj("""{"owner_id":"1","owner":"chr_0001_test","skill_inst_id":"33","phase":"start","skill":null,"binding":{"level":3}}""") } })
            check(CaptureReplay.Events(continued.Append(other)).Last().Data.Get("skill") is EvidenceNull,
                "Only a matching unbound actor/instance pair can borrow a skill label");
        foreach (var expired in new[] {
            remap with { Data = Obj("""{"entity_id":"1","template":"chr_0002_else"}""") },
            remap with { Type = "entity_die", Data = Obj("""{"entity_id":"1"}""") },
            remap with { Type = "game_instance" }, remap with { Type = "squad" },
            Cast(18,"b","\"chr_0001_test_other\"") })
            check(CaptureReplay.Events(continued.Append(expired).Append(Cast(19,"b","null"))).Last().Data.Get("skill") is EvidenceNull,
                "The previous character binding expires on replacement, death, scene or party change");
        check(CaptureReplay.Events([named,Cast(13,"a","null")]).Last().Data.Get("skill") is EvidenceNull &&
            CaptureReplay.Events([named,unnamed]).Last().Data.Get("skill") is EvidenceNull,
            "A normal cast or a fresh session cannot use the previous skill name");
        TraceEvent Dynamic(string type = "Skill", string instance = "33", string owner = "1") => new(19,
            unnamed.CapturedAtMs, "blackboard_dynamic", Obj($$$$"""
                {"owner_id":"1","skill":"chr_0001_test_normal_skill","observation":{"template_type":"{{{{type}}}}",
                 "owner_id":"{{{{owner}}}}","trigger_type":0,"environment_inst_id":"{{{{instance}}}}"}}
                """), Obj("""{"session_id":"b","owner_id":"1","operation_seq":19}"""), unnamed.ClientTickMs);
        TraceEvent[] firstCast = [..sample[1..8],unnamed];
        var identified = CaptureReplay.Events(firstCast.Append(Dynamic())).TakeLast(2).ToArray();
        check(identified[0].Data.Get("skill") is EvidenceText { Value: "chr_0001_test_normal_skill" } &&
            identified[0].Data.Get("skill_resolution") is EvidenceText { Value: "adjacent_skill_action" } &&
            identified[0].Sequence == unnamed.Sequence && identified[1].Type == "blackboard_dynamic" &&
            CaptureReplay.Events(firstCast).Last() == unnamed,
            "A matching first skill action identifies the preceding cast without moving its timestamp or losing the last row");
        foreach (var other in new[] { Dynamic("Buff"), Dynamic(instance:"34"), Dynamic(owner:"2"),
            Dynamic() with { ClientTickMs = 181 }, Dynamic() with { CapturedAtMs = 12345 },
            Dynamic() with { Source = Obj("""{"session_id":"b","owner_id":"1","operation_seq":20}""") } })
            check(CaptureReplay.Events(firstCast.Append(other)).TakeLast(2).First().Data.Get("skill") is EvidenceNull,
                "Another action, clock, owner, instance or environment cannot identify an unresolved cast");

        static string Raw(string session, int op, int time) => $$$$"""
            {"type":"BattleOpTriggerAction","session_id":"{{{{session}}}}","timestamp_ms":{{{{time}}}},"seq_id":{{{{op}}}},"client_tick_tms":{{{{op*10}}}},
            "action":{"damage_action":{"attacker_id":1,"details":[{"target_id":2,"value":-100}]}}}
            """;
        string[] raw = [Raw("a",15,100),Raw("a",16,101),Raw("b",15,200),Raw("b",16,201),Raw("b",17,202)];
        check(CaptureReplay.SessionRows(raw,default).Select(row => row.Line).SequenceEqual([0,1,4]),
            "Raw-session replay keeps original line positions for prefix validation");
        var noTarget = raw.Select(line => line.Replace("\"target_id\":2,", "")).ToArray();
        check(CaptureReplay.SessionRows(noTarget,default).Count() == raw.Length,
            "Time and operation numbers alone cannot prove the identity of a hit");
        var altered = sample.ToArray();
        altered[5] = altered[5] with { Data = Obj("""{"actors":{"attacker_id":"1","target_id":"2"},"amounts":{"value":-100},"action":{"skill_level":5}}""") };
        altered[1] = altered[1] with { Data = Obj("""{"actors":{"attacker_id":"1","target_id":"2"},"amounts":{"value":-100},"action":{"skill_level":6}}""") };
        check(CaptureReplay.Events(altered).SequenceEqual(altered), "Conflicting observed skill levels prevent replay suppression");
        TraceEvent Legacy(string type, string data, string session) => new(1,100,type,Obj(data),
            Obj($$"""{"session_id":"{{session}}","operation_seq":15}"""),150);
        var creation = """{"observation":{"buff_inst_id":"77"}}""";
        var firstBoard = Legacy("buff_blackboard","""{"buff_inst_id":"77","values":[{"key":"count","value":1}]}""","a");
        var secondBoard = Legacy("buff_blackboard","""{"buff_inst_id":"77","values":[{"key":"count","value":2}]}""","b");
        TraceEvent[] changedBoard = [firstBoard,Legacy("buff_creation",creation,"a"),sample[2],
            secondBoard,Legacy("buff_creation",creation,"b"),sample[6],sample[7]];
        check(CaptureReplay.Events(changedBoard).SequenceEqual(changedBoard),
            "A changed v2 blackboard is independent evidence even if creation metadata matches");
        var folder = Directory.CreateTempSubdirectory("endfield-reconnect-");
        try
        {
            foreach (var version in new[] { 2, 3 })
            {
                var volume = folder.CreateSubdirectory("v" + version);
                var path = Path.Combine(volume.FullName, "trace.jsonl");
                File.WriteAllBytes(path,Bytes(version,sample));
                var record = new HistoryCatalog().Read(path,true).Single();
                var selected = HistorySelection.Read(record).Events;
                var export = Path.Combine(volume.FullName, "trace.log");
                TraceExportService.ExportBattle(record,export);
                var body = TraceExportService.LoadIntegrity(export);
                check(selected.Count(row => row.Type == "damage") == 3 && body.Issues.Count == 0 &&
                    body.RawContent.Split(" HP_V2 ").Length == 4 && body.RawContent.Contains(" HP_V2 #7 ") &&
                    new HistoryCatalog().Read(export,true).Count == 1,
                    "Both JSONL versions index and export one complete battle for a verified reconnect");
            }
        }
        finally { folder.Delete(true); }
    }
}
