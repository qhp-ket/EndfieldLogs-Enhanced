using System.Numerics;
using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Runtime.Tracing.TraceData;

namespace EndfieldLogs.Runtime.Events;

internal sealed partial class BattleEventBuilder
{
    // The action environment owns the trigger, not necessarily the applied effect.
    private static EvidenceObject TriggerOrigin(EvidenceObject e)
    {
        var action = Obj(e.Get("action"));
        Dictionary<string, EvidenceValue> fields = new()
        {
            ["action_id"] = action.Get("action_id"), ["action_type"] = action.Get("action_type"),
            ["runtime_case"] = e.Get("action_runtime_case"), ["trigger_type"] = e.Get("trigger_type"),
            ["environment_type"] = e.Get("template_type"), ["environment_inst_id"] = e.Get("inst_id"),
        };
        foreach (var key in new[] { "owner_type", "trigger_owner_id", "template_str_id", "template_int_id",
            "template_id_case", "operation_payload_case" })
            if (e.Fields.TryGetValue(key, out var field)) fields[key] = field;
        // The decoder normally projects the same field in text and integer form.
        if (e.Fields.TryGetValue("trigger_inst_id", out var instance) && S(instance) != S(e.Get("inst_id")))
            fields["trigger_inst_id"] = instance;
        if (action.Get("finish_buff_action") is EvidenceObject finish && finish.Fields.TryGetValue("finish_layer_cnt", out var layers))
            fields["finish_layer_cnt"] = layers;
        return new(fields);
    }

    private static void AddTriggerDetail(Dictionary<string, EvidenceValue> fields, EvidenceObject e, EvidenceObject detail)
    {
        fields["origin"] = TriggerOrigin(e);
        foreach (var key in new[] { "buff_input_index", "buff_num_id", "buff_id", "assigned_items", "source_id", "target_id" })
            if (detail.Fields.TryGetValue(key, out var value)) fields[key == "source_id" ? "source_actor_id" : key] = value;
    }

    private void IncompleteBuff(long ts, EvidenceObject e, EvidenceObject? detail, int? index, string reason)
    {
        var fields = new Dictionary<string, EvidenceValue>
        {
            ["reason"] = new EvidenceText(reason), ["source_event"] = e.Get("type"),
            ["buff_inst_id"] = (detail ?? e).Get("buff_inst_id"),
        };
        if (detail != null) AddTriggerDetail(fields, e, detail);
        else
        {
            foreach (var key in new[] { "buff_template_id", "buff_src_type", "buff_src_args", "client_add_ts", "operation_payload_case",
                "int_id", "str_id", "src_inst_id", "target_inst_id", "assigned_items", "reduce_layer", "force" })
                if (e.Fields.TryGetValue(key, out var field) && field is not (EvidenceNull or EvidenceObject { Fields.Count: 0 }))
                    fields[key switch { "src_inst_id" => "source_actor_id", "target_inst_id" => "target_id", _ => key }] = field;
        }
        AppendStructured(ts, "buff_unresolved", new(fields), e, index);
    }

    private void EmitApplication(long ts, EvidenceObject e, EvidenceObject? detail, int? detailIndex, BigInteger uid,
        string template, string reported, string owner, string source, BigInteger? targetId, BigInteger? srcId,
        EvidenceValue assigned, bool prior, bool changed)
    {
        var fields = Make(("buff_inst_id", uid), ("target_id", targetId), ("source_actor_id", srcId),
            ("template", template == "unknown_buff" ? null : template)).Fields.ToDictionary();
        // One operation detail always survives. Only a change to the visible instance
        // opens a lifecycle row; repeated applications do not restart its timer.
        if (changed) fields["buff_seq"] = new EvidenceInteger(++buffSeq);
        if (prior) fields["prior_uid_observed"] = new EvidenceBoolean(true);
        if (owner != "?") fields["owner"] = new EvidenceText(owner);
        if (source != "?") fields["source"] = new EvidenceText(source);
        if (detail != null)
        {
            AddTriggerDetail(fields, e, detail);
            if (reported != template) fields["reported_template"] = new EvidenceText(reported);
        }
        else
        {
            foreach (var key in new[] { "client_add_ts", "buff_src_type", "buff_src_args" })
                if (e.Fields.TryGetValue(key, out var value)) fields[key] = value;
            var id = Obj(e.Get("buff_template_id"));
            if (id.Fields.Count > 0) fields["buff_template_id"] = id;
            // Preserve a conflicting projection rather than overwriting the oneof.
            if (e.Fields.TryGetValue("int_id", out var number) && !Equals(number, id.Get("int_id"))) fields["buff_num_id"] = number;
            if (e.Fields.TryGetValue("str_id", out var literal) && !Equals(literal, id.Get("str_id"))) fields["buff_id"] = literal;
            if (assigned is EvidenceObject map)
            {
                // Maps have significant encounter order for the independent export.
                // Keep dynamic-only and nonnumeric entries as well as scalar values.
                if (map.Get("blackboard") is EvidenceObject board)
                    fields["initial_blackboard"] = new EvidenceArray(board.Fields.Select(pair =>
                        (EvidenceValue)new EvidenceArray([new EvidenceText(pair.Key), pair.Value])).ToArray());
                if (map.Fields.Count > (fields.ContainsKey("initial_blackboard") ? 1 : 0))
                    fields["assignment_extra"] = new EvidenceObject(map.Fields.Where(pair =>
                        pair.Key != "blackboard" || !fields.ContainsKey("initial_blackboard")).ToDictionary());
            }
            else if (assigned is not EvidenceNull) fields["assigned_items"] = assigned;
        }
        AppendStructured(ts, "buff_apply", new(fields), e, detailIndex);
    }
}
