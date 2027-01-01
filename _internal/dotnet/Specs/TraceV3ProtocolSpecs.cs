using EndfieldLogs.Runtime.Events;
using EndfieldLogs.Capture.Framing;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Models;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Protocol;
using EndfieldLogs.Runtime.Capture;
using EndfieldLogs.Runtime.Sessions;
using EndfieldLogs.Runtime.Tracing;
using Google.Protobuf;

internal static partial class TraceV3Specs
{
    private static void Protocol(Action<bool, string> check)
    {
        const string packet = """
        {"client_data":{"op_list":[
          {"op_type":"BattleOpAddBuff","seq_id":1,"owner_id":"3","generation":9,"client_tick_tms":"81",
           "add_buff_op_data":{"buff_inst_id":"77","buff_id":{"type":"Buff","str_id":"buff_physical_no_guard"},
            "src_inst_id":"2","target_inst_id":"8","client_add_ts":"1234567891234","buff_src_type":3,"buff_src_args":"origin",
            "assigned_items":{"blackboard":{"duration":{"float_value":20},"changing":{"is_dynamic":true}}}}},
          {"op_type":"BattleOpAddBuff","seq_id":2,"add_buff_op_data":{"buff_inst_id":"4294967295",
            "buff_id":{"type":"Buff","str_id":"buff_physical_no_guard"},"src_inst_id":"1","target_inst_id":"8"}},
          {"op_type":"BattleOpFinishBuff","seq_id":3,"owner_id":"3","generation":9,"finish_buff_op_data":{"buff_inst_id":"77","reduce_layer":1}},
          {"op_type":"BattleOpAddBuff","seq_id":4,"add_buff_op_data":{"buff_inst_id":"4294967295",
            "buff_id":{"type":"Buff","str_id":"buff_physical_no_guard"},"src_inst_id":"2","target_inst_id":"8"}},
          {"op_type":"BattleOpFinishBuff","seq_id":5,"finish_buff_op_data":{"buff_inst_id":"77","reduce_layer":1,"force":true}},
          {"op_type":"BattleOpAddBuff","seq_id":6},
          {"op_type":"BattleOpSkillStartCast","seq_id":7,"owner_id":"2","skill_start_cast_op_data":{"inst_id":"123",
           "target":{"targets":[{"target_id":"8"},{"target_id":"9"}]},"atb_data":{"atb_value":137,"client_tick_ts":"83"}}},
          {"op_type":"BattleOpUpdateAtbInfo","seq_id":8,"client_tick_tms":"85","update_atb_info_op_data":{"atb_data":{"atb_value":38,"client_tick_ts":"84"}}}
        ]}}
        """;
        var descriptor = ProtocolCatalog.Messages["CS_BATTLE_OP"];
        var bytes = JsonParser.Default.Parse(packet, descriptor).ToByteArray();
        List<BattleLogEvent> operations = [];
        GameSessionBusiness session = new("synthetic", operations.Add);
        session.Process(new DecodedMessage("cs", "CS_BATTLE_OP", 1, new(), descriptor.Parser.ParseFrom(bytes), bytes), 1000);
        List<TraceEvent> items = [];
        List<BuffChange> hud = [];
        TraceBridge bridge = new(_ => throw new Exception(), eventSink: items.Add) { BuffChanged = hud.Add };
        foreach (var op in operations) bridge.Handle(op);
        bridge.FlushPending();
        var events = Read(Bytes(3, items));
        var first = events.First(item => item.Type == "buff_apply");
        check(first.Data.Get("client_add_ts") is EvidenceInteger { Value: var added } && added == 1234567891234 &&
            first.Data.Get("buff_src_args") is EvidenceText { Value: "origin" } && first.Data.Get("buff_src_type") is EvidenceInteger { Value: var kind } && kind == 3 &&
            first.Data.Get("initial_blackboard") is EvidenceArray { Items.Count: 2 } && first.ClientTickMs == 81,
            "Direct BUFF packet preserves source, client add clock and dynamic keys independently");
        var reduce = events.Single(item => item.Type == "buff_reduce");
        check(reduce.Data.Get("remaining_layers") is EvidenceInteger { Value.IsOne: true } &&
            reduce.Source.Get("owner_id") is EvidenceText { Value: "3" } && reduce.Source.Get("generation") is EvidenceInteger { Value: var generation } && generation == 9 &&
            !TraceLegacyExporter.Lines(reduce, 0).Any(), "A proven partial reduction does not close the instance or manufacture a legacy end");
        check(events.Single(item => item.Type == "buff_end").Data.Get("force") is EvidenceBoolean { Value: true },
            "Force ends even a known multi-layer group");
        var incomplete = events.Single(item => item.Type == "buff_unresolved");
        check(incomplete.Data.Get("reason") is EvidenceText { Value: "missing_buff_instance" } &&
            !TraceLegacyExporter.Lines(incomplete, 0).Any(), "Empty direct operation remains auditable without a fictional grant");
        var cast = events.Single(item => item.Type == "skill_cast");
        check(cast.Data.Get("cast_targets") is EvidenceArray { Items.Count: 2 } && cast.Data.Get("cast_atb") is EvidenceObject &&
            events.Single(item => item.Type == "atb") is { ClientTickMs: 85 } atb &&
            atb.Data.Get("atb_tick_ms") is EvidenceInteger { Value: var clock } && clock == 84,
            "Cast target and balance snapshots do not create duplicate ATB updates or conflate clocks");
        var stream = StructuredDamageSpecs.Stream();
        foreach (var item in events) stream.Accept((int)item.Sequence, item);
        check(stream.Skills.AtbObservations.Count == 1, "Cast balance is evidence only");
        LiveBuffInstances active = new();
        foreach (var change in hud)
        {
            var update = active.Observe(change);
            if (change.RemainingLayers != null) check(update?.Applications == 1 && !change.Ended, "HUD reduces only the named group");
        }
        check(!active.Enabled.Any(), "Explicit removal clears HUD state");
    }

    private static void Restart(Action<bool, string> check)
    {
        using var trace = TraceRecording.CreateStructured(_ => { }, Header(3));
        RecordingContext context = new(trace);
        static BattleLogEvent Event(string type, long time, string json) =>
            new("s", time, type, Obj(json).Fields.ToDictionary(pair => pair.Key, pair => (object?)pair.Value));
        context.Observe(Event("BattleOpTriggerAction", 10, """
            {"operation_owner_id":"7","seq_id":4,"trigger_type":0,"inst_id":12,
             "action":{"action_type":"BattleActionCreateBuff","action_id":21,"damage_action":{"details":[{"value":50}]},
             "create_buff_action":{"details":[{"target_id":"8","source_id":"1","buff_inst_id":"71","buff_id":"buff_test"},
             {"target_id":"9","source_id":"2","buff_inst_id":"72","buff_id":"buff_physical_no_guard"},
             {"target_id":"9","source_id":"1","buff_inst_id":"4294967295","buff_id":"buff_physical_no_guard"},
             {"target_id":"9","source_id":"2","buff_inst_id":"4294967295","buff_id":"buff_physical_no_guard"}]}}}
            """));
        context.Observe(Event("BattleOpSetBuffEnableState", 11, """{"owner_id":"9","seq_id":5,"states":{"71":true,"72":false}}"""));
        context.Observe(Event("BattleOpTriggerAction", 12, """{"trigger_type":2,"action":{"create_buff_action":{"details":[{"buff_inst_id":"71"}]}}}"""));
        TraceEvent[] Replay()
        {
            List<TraceEvent> output = [];
            TraceBridge seed = new(_ => throw new Exception(), eventSink: output.Add);
            foreach (var row in context.Snapshot()) seed.Handle(row);
            seed.FlushPending();
            return output.ToArray();
        }
        var seeded = Replay();
        var grants = seeded.Where(item => item.Type == "buff_apply").ToArray();
        check(grants.Select(item => (int)((EvidenceInteger)item.Source.Get("detail_index")).Value).SequenceEqual([1,2,3]) &&
            grants.All(item => ((EvidenceObject)item.Data.Get("origin")).Get("action_id") is EvidenceInteger { Value: var id } && id == 21),
            "Restart preserves surviving detail ordinals, action identity and repeated layers");
        check(seeded.Length == 4 && seeded.Count(item => item.Type == "buff_enable") == 1 &&
            context.Snapshot().All(row => !TraceData.Json(TraceData.Value(row.Payload)).Contains("damage_action")),
            "Restart excludes removed and sibling damage details and filters the enable map per UID");
        context.Observe(Event("BattleOpTriggerAction", 13, """{"trigger_type":0,"action":{"finish_buff_action":{"finish_layer_cnt":1,"finish_buffs":[{"buff_inst_id":"72","target_id":"9"}]}}}"""));
        check(Replay().Last().Data.Get("remaining_layers") is EvidenceInteger { Value: var left } && left == 2,
            "Action-level reduction replays while both surviving layers retain their source");
        context.Observe(Event("BattleOpTriggerAction", 14, """{"trigger_type":0,"action":{"finish_buff_action":{"finish_buffs":[{"buff_inst_id":"72"}]}}}"""));
        check(context.Snapshot().Count == 0, "An explicit action finish removes all context for that instance");
        context.Clear();
    }
}
