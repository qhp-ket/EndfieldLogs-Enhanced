using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Tracing;

internal static partial class TraceV3Specs
{
    private static void Corrosion(Action<bool, string> check)
    {
        const string key = "buff_common_natural_fire_triggered";
        var create = Obj("""
            {"type":"BattleOpTriggerAction","session_id":"s","timestamp_ms":200,"operation_owner_id":"8","generation":1,"seq_id":21,
            "trigger_owner_id":"8","trigger_inst_id":"17","inst_id":17,"owner_type":"1","template_type":"Buff","template_str_id":"buff_common_natural_fire_triggered_wrapper","trigger_type":0,
            "template_id":{"type":"Buff","str_id":"buff_common_natural_fire_triggered_wrapper"},"template_id_case":"str_id","operation_payload_case":"trigger_action_op_data",
            "action_runtime_case":"create_buff_action","action":{"action_type":"BattleActionCreateBuff","action_id":4,
            "create_buff_action":{"details":[{"buff_inst_id":"70","target_id":"8","source_id":"2","buff_input_index":0,"buff_id":"buff_common_natural_fire_triggered",
            "assigned_items":[
            {"target_key":"def_decrease","numeric_value":-46.370308,"use_direct_value":true},
            {"target_key":"additional_def_decrease","numeric_value":0.0,"use_direct_value":true},
            {"target_key":"max_def_decrease","numeric_value":-38.64192,"use_direct_value":true}]}]}}}
            """);
        Dictionary<string, EvidenceObject> roots = new()
        {
            [key + "_wrapper"] = Obj("""{"serverActionIndex":4,"isEnable":true,"$type":"Beyond.Gameplay.Core.CreateBuffAction.Data"}"""),
            [key] = Obj("""
                {"stackingSettings":{"stackingType":"Stack","identifierType":"StackingKey","stackingKey":"natural_triggered","maxStackCnt":1},
                 "attributeModifier":{"attributeModifiers":[
                   {"attributeType":"FireResistance","formulaItem":"BaseAddition","modifyAttributeType":"Specific",
                    "param":{"useBlackboardKey":true,"blackboardKey":"def_decrease"}},
                   {"attributeType":"FireResistance","formulaItem":"BaseAddition","modifyAttributeType":"Specific",
                    "param":{"useBlackboardKey":true,"blackboardKey":"additional_def_decrease"}}]}}
                """),
        };
        Dictionary<string, string> numbers = [];
        var packets = new EndfieldLogs.Core.Catalog.PacketBuffCatalog(roots, new Dictionary<string, IReadOnlyList<EvidenceObject>>(), numbers);
        var approval = new EffectApproval(Obj("""
            {"verified_effects":{"buff_common_natural_fire_triggered":{"dynamic":true,"effects":[
              {"zone":"res","bb_key":"def_decrease"},{"zone":"res","bb_key":"additional_def_decrease"}]}}}
            """), roots, numbers, numbers);
        DynamicEffectSpecificationCatalog catalog = new(approval, new(approval, new(roots, new Dictionary<string, EvidenceObject>(), approval), new(roots)), roots, packets);
        foreach (var version in new[] { 2, 3 })
        {
            List<TraceEvent> events = [];
            TraceBridge bridge = new(_ => throw new Exception(), eventSink: events.Add, traceVersion: version);
            bridge.Handle(create);
            bridge.FlushPending();
            BuffInstanceState state = new(packets, roots, numbers, k => k, k => k);
            BuffPacketObservations observations = new(state);
            int line = 0;
            foreach (var item in Read(Bytes(version, events)))
            {
                ++line;
                var named = item with { Data = new(new Dictionary<string, EvidenceValue>(item.Data.Fields)
                {
                    ["source"] = new EvidenceText("chr_0032_lizhiyan"), ["owner"] = new EvidenceText("eny_0120_klbear_tower015"),
                }) };
                if (item.Type == "buff_apply") BuffApplication.Accept(named, line, state, observations, numbers);
                else if (item.Type is "buff_start" or "buff_blackboard") StructuredBuff.Accept(named, line, state);
                else if (item.Type is "buff_creation" or "buff_origin") StructuredBuffPacket.Accept(item, line, observations);
                if (item.Type == "buff_creation")
                    check(catalog.Collect(BuffReportEvidence.Project(state.Records.Single())).Effects.Count == 0,
                        "A creation without its bound origin cannot supply a resistance value");
            }
            var row = state.Records.Single();
            var record = BuffReportEvidence.Project(row);
            EvidenceObject Window(EvidenceObject input) => new(new Dictionary<string, EvidenceValue>(input.Fields)
            {
                ["start_ts_ms"] = new EvidenceInteger(200), ["end_ts_ms"] = new EvidenceInteger(500),
                ["dynamic_effects"] = new EvidenceArray(catalog.Collect(input).Effects.Cast<EvidenceValue>().ToArray()),
            });
            var initial = Window(record);
            var result = EffectWindowEvaluation.At(initial, new(250, 10, 21, "s"));
            check(row.AttributeRefreshSnapshots.Count == 0 && result.Effects is [EvidenceObject effect]
                && effect.Get("rate") is EvidenceReal { Value: 46.370308 }
                && effect.Get("resistance_point_source") is EvidenceText { Value: "packet_bb_creation" },
                $"V{version}: inherited corrosion above the new cap is effective without inventing a refresh");
            check(EffectWindowEvaluation.At(initial, new(250, 10, 20, "s")).Effects.Count == 0
                && EffectWindowEvaluation.At(initial, new(250, 10, 21, "other")).Effects.Count == 0
                && EffectWindowEvaluation.At(initial, new(501, 10, 23, "s")).Effects.Count == 0,
                "Creation evidence cannot cross the operation, session or expiration boundary");
            var updated = Window(new(new Dictionary<string, EvidenceValue>(record.Fields)
            {
                ["attribute_refresh_snapshots"] = Obj("""
                    {"rows":[{"ts_ms":300,"line_no":11,"operation_seq":22,"session_id":"s","status":"attribute_parameters_observed",
                              "bb_values":{"def_decrease":-20,"additional_def_decrease":-2}},
                             {"ts_ms":400,"line_no":12,"operation_seq":23,"session_id":"s","status":"missing_attribute_parameters"}]}
                    """).Get("rows"),
            }));
            check(EffectWindowEvaluation.At(updated, new(250, 10, 21, "s")).Effects is [EvidenceObject applied]
                && applied.Get("rate") is EvidenceReal { Value: 46.370308 }
                && EffectWindowEvaluation.At(updated, new(300, 11, 22, "s")).Effects is [EvidenceObject refreshed]
                && refreshed.Get("rate") is EvidenceReal { Value: 22 }
                && EffectWindowEvaluation.At(updated, new(400, 12, 23, "s")).Effects.Count == 0,
                "Confirmed refresh replaces the initial value and an unresolved refresh cannot revive it");

            var conflict = new EvidenceObject(new Dictionary<string, EvidenceValue>(record.Fields)
            {
                ["repeated_creation_observations"] = EvidenceJson.Parse("""[{"status":"conflicting"}]"""),
            });
            check(catalog.Collect(conflict).Effects.Count == 0, "Conflicting creation evidence cannot seed corrosion");
            var anchor = (EvidenceObject)((EvidenceArray)record.Get("creation_observations")).Items.Single();
            var origin = (EvidenceObject)((EvidenceArray)record.Get("origin_observations")).Items.Single();
            static EvidenceArray NewInstance(EvidenceObject evidence) => new([new EvidenceObject(new Dictionary<string, EvidenceValue>(evidence.Fields)
            {
                ["buffUid"] = new EvidenceText("71"), ["operationSeq"] = new EvidenceInteger(24),
            })]);
            var replacement = Window(new(new Dictionary<string, EvidenceValue>(record.Fields)
            {
                ["uid"] = new EvidenceText("71"),
                ["creation_observations"] = NewInstance(anchor), ["origin_observations"] = NewInstance(origin),
            }));
            var hit = Obj("""{"character_key":"attacker","target_actor_id":"8","element":"fire"}""");
            hit = new(new Dictionary<string, EvidenceValue>(hit.Fields) { ["target_character_key"] = record.Get("target_character_key") });
            var overlap = EffectStackSelection.Select(hit, [replacement, initial], new(350, 14, 25, "s"), new(roots));
            check(overlap.UnresolvedZones.Count == 0 && overlap.EffectsAtHit[0].Count == 1 && overlap.EffectsAtHit[1].Count == 0,
                "A hit between replacement and removal uses exactly the newer single-slot corrosion, independent of record order");
        }
    }
}
