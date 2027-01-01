using EndfieldLogs.Runtime.Events;
using System.Text;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Resources;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Tracing;

internal static partial class TraceV3Specs
{
    private static EvidenceObject Obj(string value) => (EvidenceObject)EvidenceJson.Parse(value);
    private static TraceHeader Header(int version) => new("synthetic", 1, null, "csharp", "test", "UTC", 0,
        new Dictionary<string, string>(), version);
    private static byte[] Bytes(int version, IEnumerable<TraceEvent> items)
    {
        using MemoryStream stream = new();
        using (TraceJsonlWriter writer = new(stream, Header(version), leaveOpen: true))
            foreach (var item in items) writer.Write(item);
        return stream.ToArray();
    }
    private static TraceEvent[] Read(byte[] data)
    {
        using TraceJsonlReader reader = new();
        List<TraceEvent> events = [];
        for (var i = 0; i < data.Length; i += 13)
            events.AddRange(reader.Feed(data.AsSpan(i, Math.Min(13, data.Length - i))).OfType<TraceEvent>());
        if (reader.PendingBytes != 0) throw new InvalidDataException("Truncated test trace");
        return events.ToArray();
    }

    internal static void Run(Action<bool, string> check)
    {
        Storage(check);
        OperationClock(check);
        Boundaries(check);
        Applications(check);
        Corrosion(check);
        Attribution(check);
        OpeningContext(check);
        Bindings(check);
        MissingEvidence(check);
        Protocol(check);
        Restart(check);
        Reconnect(check);
    }

    private static void Storage(Action<bool, string> check)
    {
        var block = Obj("""
            {"action":{"action_id":1,"template_int_id":91,"skill":"chr_0010_alpha_normal_skill","event_inst_id":"18446744073709551615"},
             "evidence":{"presence":{"detail_index":0,"has_battle_report_info":true},"processor_debug_args":{"proof_ref":99,"owner_id":"opaque"}},
             "amounts":{"value":-0.0,"is_crit":false}}
            """);
        var attributes = Obj("""{"attributes":[{"attr_type":4,"value":-0.0,"basic_value":0},{"attr_type":4,"value":null,"basic_value":1.0}]}""");
        var source = Obj("""{"session_id":"first","detail_index":0,"owner_id":"18446744073709551615"}""");
        TraceEvent[] events = [
            new(1, 101, "damage", block, source, 0), new(2, 100, "damage", block, source, 0),
            new(3, 102, "entity_stats", attributes, Obj("""{"session_id":"second"}""")),
            new(4, 103, "entity_stats", Obj("""{"attributes":[{"attr_type":4,"note":"unknown"}]}"""), source),
            new(5, 104, "future", Obj("""{"template_ref":23,"value":{"proof_ref":3},"中文":false}"""), source),
        ];
        var bytes = Bytes(3, events);
        var text = Encoding.UTF8.GetString(bytes);
        check(text.Contains("\"version\":3") && text.Contains("\"proof_ref\":1") && text.Contains("\"hit_ref\":1")
            && text.Contains("\"attribute_rows\":[[4,0,-0.0],[4,1.0,null]]") && !text.Contains("entity_ref"),
            "V3 repeats only typed blocks; wide identities are direct and ordered attributes keep numeric types");
        var result = Read(bytes);
        check(result.Select(TraceJsonl.Serialize).SequenceEqual(events.Select(TraceJsonl.Serialize)),
            "Tiny reads restore session changes, opaque debug keys, missing fields, future types and independent clocks");
        check(result.All(item => ReferenceEquals(TraceEventSnapshot.Capture(item), item)),
            "Expanded references and tuples remain recursively immutable");
        var v2 = Read(Bytes(2, events.Take(4)));
        check(v2.Select(TraceJsonl.Serialize).SequenceEqual(events.Take(4).Select(TraceJsonl.Serialize)),
            "Explicit v2 output and input still use the earlier reference contract");
        string definition = text.Split('\n').Single(line => line.Contains("\"kind\":\"proof\"")) + "\n";
        foreach (var broken in new[] {
            text.Replace(definition, ""), text.Replace(definition, definition + definition),
            text.Replace("\"proof_ref\":1", "\"proof_ref\":1,\"presence\":{}"),
            text.Replace("\"hit_ref\":1", "\"hit_ref\":2"),
            text.Replace("\"kind\":\"proof\"", "\"kind\":\"unknown\""),
            text.Replace("[4,0,-0.0]", "[4,0]"), text.Replace("\"version\":3", "\"version\":4")
        })
        {
            try { Read(Encoding.UTF8.GetBytes(broken)); throw new Exception("Invalid v3 data was accepted"); }
            catch (InvalidDataException) { check(true, "Malformed or conflicting v3 field definitions fail closed"); }
        }
    }

    private static void OperationClock(Action<bool, string> check)
    {
        var clock = Obj("""{"source":"CS_BATTLE_OP","tick_ms":480}""");
        var origin = Obj("""{"session_id":"a","operation_seq":55}""");
        var first = Obj("""{"session_id":"a","operation_seq":55,"detail_index":0,"owner_id":"2"}""");
        var next = Obj("""{"session_id":"a","operation_seq":55,"detail_index":1,"owner_id":"2"}""");
        var empty = Obj("{}");
        TraceEvent[] rows = [
            new(1, 100, "clock_tick", clock, origin), new(2, 100, "damage", empty, first, 480),
            new(3, 100, "damage", empty, next, 480), new(4, 101, "damage", empty, next, 480),
            new(5, 100, "damage", empty, first, 480), new(6, 100, "clock_tick", clock, origin),
            new(7, 100, "atb", empty, origin, 481), new(8, 100, "clock_tick", clock, origin),
            new(9, 100, "atb", empty, Obj("""{"session_id":"b","operation_seq":55}"""), 480),
            new(10, 100, "clock_tick", clock, origin),
            new(11, 100, "atb", empty, Obj("""{"session_id":"a","operation_seq":56}"""), 480),
        ];
        var bytes = Bytes(3, rows);
        var text = Encoding.UTF8.GetString(bytes);
        check(text.Split('\n').Count(line => line.Contains("\"clock_ref\":1,")) == 2 &&
            Read(bytes).Select(TraceJsonl.Serialize).SequenceEqual(rows.Select(TraceJsonl.Serialize)),
            "Only contiguous details with the same session, operation and both clocks reuse the sample");
        foreach (var broken in new[] {
            text.Replace("\"clock_ref\":1,", "\"clock_ref\":2,"),
            text.Replace("\"clock_ref\":1,", "\"clock_ref\":1,\"operation_seq\":55,"),
            text.Replace("\"clock_ref\":1,", "\"clock_ref\":1,\"session_id\":\"a\","),
            text.Replace("\"seq\":2,", "\"seq\":2,\"captured_at_ms\":100,"),
        })
        {
            try { Read(Encoding.UTF8.GetBytes(broken)); throw new Exception("Invalid sample reference accepted"); }
            catch (InvalidDataException) { check(true, "A sample cannot be missing or shadowed by inline operation fields"); }
        }
    }

    private static void Applications(Action<bool, string> check)
    {
        const string add = """
            {"type":"BattleOpAddBuff","session_id":"s","timestamp_ms":200,"operation_owner_id":"2","generation":1,"seq_id":21,
             "buff_inst_id":70,"target_inst_id":8,"src_inst_id":2,"str_id":"buff_test","buff_template_id":{"type":"Buff","str_id":"buff_test"},
             "assigned_items":{"blackboard":{"z":{"float_value":-0.123456789},"display":{"str_value":"hello"},"dynamic":{"is_dynamic":true},"a":{"float_value":0}}}}
            """;
        const string grant = """
            {"buff_inst_id":"4294967295","target_id":"8","source_id":"1","buff_input_index":7,"buff_num_id":643,
             "buff_id":"buff_physical_no_guard","assigned_items":[]}
            """;
        var action = """
            {"type":"BattleOpTriggerAction","session_id":"s","timestamp_ms":300,"operation_owner_id":"2","generation":1,"seq_id":22,
             "trigger_owner_id":"9","inst_id":17,"owner_type":"1","template_type":"Buff","template_int_id":5135,"trigger_type":0,
             "action_runtime_case":"create_buff_action","action":{"action_type":"BattleActionCreateBuff","action_id":6,
             "create_buff_action":{"details":[GRANTS]}}}
            """.Replace("GRANTS", string.Join(",", Enumerable.Repeat(grant, 4)));
        TraceEvent[] Build(int version)
        {
            List<TraceEvent> events = [];
            TraceBridge bridge = new(_ => throw new Exception(), eventSink: events.Add, traceVersion: version);
            bridge.Handle(Obj(add)); bridge.Handle(Obj(action)); bridge.FlushPending();
            return events.ToArray();
        }
        var live = Build(3);
        List<EndfieldLogs.Core.Events.BattleEvent> native = [];
        BattleEventBuilder producer = new(native.Add);
        producer.Handle(Obj(add)); producer.Handle(Obj(action)); producer.FlushPending();
        check(native.All(item => item is not TraceEvent && item.Grant.Template != null) &&
            Bytes(3, native.Select(TraceModel.Encode).ToArray()).SequenceEqual(Bytes(3, live)),
            "Native grants and the standalone v3 encoder produce byte-identical volumes");
        var disk = Read(Bytes(3, live));
        var old = Read(Bytes(2, Build(2)));
        check(live.Length == 5 && live.All(item => item.Type == "buff_apply") && old.Length > live.Length &&
            live.Select(TraceJsonl.Serialize).SequenceEqual(disk.Select(TraceJsonl.Serialize)),
            "One direct application and four identical trigger details round trip exactly");
        var grants = disk.Skip(1).ToArray();
        check(grants.Select(item => (int)((EvidenceInteger)item.Source.Get("detail_index")).Value).SequenceEqual([0,1,2,3]) &&
            grants.All(item => item.Data.Get("buff_input_index") is EvidenceInteger { Value: var input } && input == 7 &&
                item.Source.Get("owner_id") is EvidenceText { Value: "2" } && item.Data.Get("source_actor_id") is EvidenceText { Value: "1" } &&
                ((EvidenceObject)item.Data.Get("origin")).Get("trigger_owner_id") is EvidenceText { Value: "9" }),
            "Separate operation, trigger and provider identities survive even when every detail shares the input index");
        check(grants.Count(item => item.Data.Fields.ContainsKey("buff_seq")) == 1,
            "Application count and lifecycle count are independent");
        var squad = new Dictionary<string,string> { ["1"] = "chr_0029_pograni" };
        var roots = new Dictionary<string, EvidenceObject>();
        var numbers = new Dictionary<string, string> { ["643"] = AttachmentTemplate.Guard };
        BuffInstanceState state = new(new(roots, new Dictionary<string, IReadOnlyList<EvidenceObject>>(), numbers),
            roots, numbers, key => key, key => key);
        BuffPacketObservations packets = new(state);
        foreach (var item in grants) BuffApplication.Accept(item, (int)item.Sequence, state, packets, squad);
        check(state.Records is [{ SourceCharacterKey: "chr_0029_pograni", ObservationOnly: true, GrantOrigin: not null }] &&
            state.UnresolvedActions.Count == 0 && state.ActiveByUid.Count == 0,
            "A shared placeholder is a valid grant, not a persistent UID or an unbound origin");
        BuffApplication.Accept(grants[0], 8, state, packets, new Dictionary<string, string>());
        check(state.Records.Count == 2 && state.Records[^1].SourceCharacterKey == null &&
            state.Records[^1].TargetActorId == "8", "A valid attachment before name resolution keeps an unknown slot");
        var signals = new ResourceSignals(squad);
        foreach (var item in disk) signals.Observe((int)item.Sequence, item);
        check(signals.Snapshot().Count == 3 && signals.Snapshot().All(row => row.Get("_grant_origin") is EvidenceObject && row.Get("source_character_key") is EvidenceText { Value: "chr_0029_pograni" }),
            "One state row and three additional grants qualify without pairing start and creation");
        check(disk.SelectMany(item => TraceLegacyExporter.Lines(item,0)).SequenceEqual(old.SelectMany(item => TraceLegacyExporter.Lines(item,0))),
            "The independent exporter writes exactly the v2 lifecycle, BB and packet proof");
        var values = BuffApplication.Blackboard(disk[0].Data);
        check(values.Keys.SequenceEqual(["z","a"]) && values["z"] == -0.123456789 && values["a"] == 0 &&
            disk[0].Data.Get("initial_blackboard") is EvidenceArray { Items.Count: 4 },
            "Ordered numeric observations, dynamic-only and string entries survive with no invented values");
    }
}
