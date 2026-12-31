using System.Text;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Resources;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Realtime;
using EndfieldLogs.Runtime.Tracing;

internal static partial class TraceV3Specs
{
    private static void Boundaries(Action<bool, string> check)
    {
        var empty = Obj("{}");
        // A full dictionary can stop learning but must continue resolving earlier definitions.
        var rows = Enumerable.Range(1, 2052).Select(i => new TraceEvent(i, i, "buff_apply",
            Obj($$"""{"buff_inst_id":"{{i}}","template":"buff_{{i}}_different_long_template"}"""), empty)).ToList();
        var single = new string('x', 5000);
        foreach (var data in new[] { rows[0].Data, rows[^1].Data, rows[^1].Data, Obj($$"""{"template":"{{single}}"}""") })
            rows.Add(new(rows.Count+1, 1, "buff_apply", data, empty));
        var bytes = Bytes(3, rows);
        var lines = Encoding.UTF8.GetString(bytes).Split('\n');
        check(lines.Count(t => t.Contains("\"kind\":\"buff\"")) == 1 && lines[^2].Contains(single) &&
            Read(bytes).Select(TraceJsonl.Serialize).SequenceEqual(rows.Select(TraceJsonl.Serialize)),
            "Dictionary limits keep fresh values inline without losing earlier observations");
        foreach (var version in new[] { 1, 2 })
        foreach (var kind in new[] { "buff_apply", "buff_reduce" })
        {
            var item = new TraceEvent(1, 42, kind, empty, empty);
            try { Bytes(version, [item]); throw new Exception("New event in old output"); }
            catch (InvalidDataException) { check(true, "New BUFF types cannot be mislabeled as an old volume"); }
            try {
                Read(Encoding.UTF8.GetBytes(TraceJsonl.Serialize(Header(version)) + TraceJsonl.Serialize(item)));
                throw new Exception("Invalid older trace accepted");
            }
            catch (InvalidDataException) { check(true, "An old header cannot select the new BUFF grammar"); }
        }
    }

    private static void Attribution(Action<bool, string> check)
    {
        const string natural = "buff_common_energy_shard_attached_natural";
        var unknown = new Origin(["", "known"]);
        var shares = unknown.Shares().ToDictionary();
        check(shares["known"] == .5 && shares[""] == .5,
            "Unknown owners keep their weight and are never allocated to a known provider");
        var reduced = Obj($$"""{"ts_ms":12,"attachment":"{{natural}}","uid":"11","remaining_layers":2}""");
        foreach (var before in new[] { false, true })
        {
            ResourceProvenance book = new();
            foreach (var name in new[] { "A", "B", "C" })
            {
                var uid = name == "A" ? "11" : "";
                book.Observe(Obj($$"""{"ts_ms":10,"event_key":"{{natural}}","uid":"{{uid}}","source_character_key":"{{name}}"}"""));
            }
            book.Reduce(Obj($$"""{"ts_ms":11,"attachment":"{{natural}}","uid":"12","remaining_layers":1}"""));
            check(book.Attached("natural",11)?.Owners is ["A","B","C"], "Another UID cannot reduce this stack");
            if (before) book.Reduce(reduced);
            var used = book.TakeNatural(12);
            if (!before) book.Reduce(reduced);
            check(used?.Owners is ["A"] && book.Attached("natural",12)?.Owners is ["B","C"] &&
                book.TakeNatural(13)?.Owners is ["B"], "A partial removal and its same-tick consumer debit one layer, in either order");
        }
    }

    private static void OpeningContext(Action<bool, string> check)
    {
        using LiveBattleSession prefix = new(() => throw new Exception(), eventCalculatorFactory: () => throw new Exception());
        var empty = Obj("{}");
        var instance = Obj("""{"buff_inst_id":"57"}""");
        var proof = Obj("""{"observation":{"buff_inst_id":"57"}}""");
        prefix.FeedEvents([
            new(1,1,"buff_end",Obj("""{"buff_inst_id":"4"}"""),empty),
            new(2,2,"buff_start",instance,empty), new(3,2,"buff_creation",proof,empty),
            new(4,2,"buff_origin",proof,empty), new(5,3,"buff_enable",proof,empty),
            new(6,4,"buff_end",instance,empty), new(7,5,"buff_enable",proof,empty),
            new(8,6,"buff_apply",instance,empty), new(9,7,"buff_reduce",instance,empty),
        ]);
        check(prefix.HistoryEventContext().Select(e => e.Sequence).SequenceEqual([2L,3,4,5,6,8,9]),
            "Opening evidence keeps both formats' state changes but no orphan end or stale enable");

        var passive = Obj("""{"template":"buff_chr_0015_lifeng_talent_1","buff_inst_id":"57","source_actor_id":"8","target_id":"8"}""");
        var closed = Obj("""{"template":"buff_chr_0020_meurs_talent_0","buff_inst_id":"58","source_actor_id":"9","target_id":"9"}""");
        var start = Obj("""{"phase":"start"}""");
        prefix.Reset();
        prefix.FeedEvents([
            new(1,1,"buff_start",passive,empty), new(2,1,"buff_blackboard",instance,empty),
            new(3,1,"buff_creation",proof,empty), new(4,2,"buff_apply",closed,empty),
            new(5,2,"buff_end",closed,empty), new(6,2,"buff_apply",Obj("""{"buff_inst_id":"59","template":"other"}"""),empty),
            new(7,3,"battle_timer",start,empty), new(8,4,"official_timer",start,empty)
        ]);
        check(prefix.HistoryEventContext().Select(e => e.Sequence).SequenceEqual([1L,2,3,8]),
            "Two opening timers retain active permanent talent evidence without expired or unrelated buffs");
        prefix.Reset();
        prefix.FeedEvents([
            new(1,1,"buff_apply",closed,empty), new(2,2,"battle_timer",start,empty),
            new(3,2,"buff_end",closed,empty), new(4,3,"official_timer",start,empty)
        ]);
        check(prefix.HistoryEventContext().Select(e => e.Sequence).SequenceEqual([1L,3,4]),
            "The matching apply and end across a packet timer remain paired");
    }

    private static void Bindings(Action<bool, string> check)
    {
        List<TraceEvent> rows = [];
        TraceBridge bridge = new(_ => throw new Exception(), eventSink: rows.Add);
        bridge.Handle(Obj("""{"type":"BattleOpSkillAttach","skill_inst_id":17,"src_inst_id":9,"template_int_id":25,"template_type":"Skill","skill_lv":4,"skill_source":"test"}"""));
        const string cast = """{"type":"BattleOpSkillStartCast","owner_id":7,"skill_inst_id":17,"timestamp_ms":1000}""";
        bridge.Handle(Obj(cast));
        bridge.Handle(Obj(cast));
        bridge.Handle(Obj("""{"type":"BattleOpSkillDetach","skill_inst_id":17}"""));
        bridge.Handle(Obj(cast));
        bridge.FlushPending();
        var disk = Read(Bytes(3, rows)).Where(e => e.Type == "skill_cast").ToArray();
        check(disk.Length == 3 && disk.Take(2).All(e =>
            e.Data.Get("binding") is EvidenceObject b && b.Get("level") is EvidenceInteger { Value: var level } && level == 4 &&
            b.Get("template_int_id") is EvidenceInteger { Value: var template } && template == 25 &&
            e.Data.Get("source_actor_id") is EvidenceText { Value: "9" } && e.Data.Get("owner_id") is EvidenceText { Value: "7" }) &&
            !disk[2].Data.Fields.ContainsKey("binding") && !disk[2].Data.Fields.ContainsKey("source_actor_id"),
            "An attached skill's generator, level and template are distinct from its caster and expire on detach");
    }

    private static void MissingEvidence(Action<bool, string> check)
    {
        List<TraceEvent> rows = [];
        TraceBridge bridge = new(_ => throw new Exception(), eventSink: rows.Add);
        bridge.Handle(Obj("""{"type":"BattleOpAddBuff","timestamp_ms":200,"buff_inst_id":4294967295,"buff_template_id":{"str_id":"buff_physical_no_guard","type":"Buff"},"src_inst_id":1,"target_inst_id":2}"""));
        bridge.Handle(Obj("""{"type":"BattleOpAddBuff","timestamp_ms":201,"buff_inst_id":4294967295,"src_inst_id":3,"target_inst_id":2}"""));
        bridge.Handle(Obj("""{"type":"BattleOpFinishBuff","timestamp_ms":202,"reduce_layer":1}"""));
        bridge.Handle(Obj("""
            {"type":"BattleOpTriggerAction","trigger_type":7,"seq_id":9,"timestamp_ms":203,"action":{"action_id":12,
             "create_buff_action":{"details":[{"buff_inst_id":"12","target_id":"2","source_id":"3","buff_input_index":5},
             {"target_id":"2","buff_input_index":6}]}}}
            """));
        bridge.FlushPending();
        var disk = Read(Bytes(3, rows));
        check(disk.Length == 5 && disk[0].Data.Get("template") is EvidenceText { Value: AttachmentTemplate.Guard } &&
            disk.Skip(1).All(e => e.Type == "buff_unresolved") &&
            disk[1].Data.Get("reason") is EvidenceText { Value: "missing_placeholder_template" } &&
            disk[2].Data.Get("reason") is EvidenceText { Value: "missing_finish_instance" },
            "No new grant, refresh or removal is inferred from the preceding placeholder");
        check(disk[3].Source.Get("detail_index") is EvidenceInteger { Value.IsZero: true } &&
            disk[4].Source.Get("detail_index") is EvidenceInteger { Value.IsOne: true } &&
            disk[4].Data.Get("buff_input_index") is EvidenceInteger { Value: var input } && input == 6 &&
            TraceLegacyExporter.Lines(disk[3], 0).Single().Contains("seq=9 triggerType=7 actionId=12") &&
            !TraceLegacyExporter.Lines(disk[4], 0).Any(),
            "Unresolved phases retain detail evidence while legacy export includes only representable diagnostics");
    }
}
