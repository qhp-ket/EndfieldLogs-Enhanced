using System.Numerics;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;
using static EndfieldLogs.Runtime.Tracing.TraceData;

namespace EndfieldLogs.Runtime.Tracing;

public sealed partial class TraceBridge
{
    private long structuredEventSequence;
    private TraceEvent StructuredDamage(EvidenceObject e, EvidenceObject damage, EvidenceObject detail, int detailIndex, EvidenceObject presence,
        long ts, string attacker, BigInteger? attackerId, string target, BigInteger? targetId, string skill, BigInteger originalTemplate, BigInteger inst)
    {
        Dictionary<string, EvidenceValue> action = new() { ["skill"] = new EvidenceText(skill), ["original_template_int_id"] = new EvidenceInteger(originalTemplate) };
        foreach (var (output, value) in new[] {
            ("skill_level", e.Get("level")), ("template_int_id", e.Get("template_int_id")),
            ("template_type", e.Get("template_type")), ("action_id", Obj(e.Get("action")).Get("action_id")),
            ("damage_unit_index", detail.Get("damage_unit_index")), })
            if (value is not EvidenceNull) action[output] = output == "template_type" ? value : Int(value) is { } number ? new EvidenceInteger(number) : EvidenceNull.Value;
        foreach (var (output, value) in new[] { ("event_inst_id", e.Get("inst_id")), ("event_owner_id", e.Get("owner_id")), ("part_inst_id", detail.Get("part_inst_id")) })
            if (value is not EvidenceNull) action[output] = value;
        var source = OperationSource(e, detailIndex);
        if (structuredV3)
        {
            var original = Obj(damage.Get("original_source_template_id"));
            if (original.Get("type") is EvidenceText originalType) action["original_template_type"] = originalType;
            if (original.Fields.TryGetValue("str_id", out var literal)) action["original_template_str_id"] = literal;
            if (!original.Fields.ContainsKey("int_id")) action.Remove("original_template_int_id");
            if (e.Get("template_str_id") is EvidenceText name) action["template_str_id"] = name;
            if (e.Get("trigger_owner_id") is EvidenceText trigger && trigger.Value != S(e.Get("owner_id")))
                action["trigger_owner_id"] = trigger;
        }
        Dictionary<string, EvidenceValue> amounts = [];
        foreach (var (input, output) in new[] { ("value", "value"), ("cur_hp", "current_hp"), ("is_crit", "is_crit") })
            if (detail.Fields.TryGetValue(input, out var value)) amounts[output] = value;
        var excluded = new HashSet<string>(["value", "cur_hp", "is_crit", "target_id", "damage_unit_index", "part_inst_id"], StringComparer.Ordinal);
        var evidence = detail.Fields.Where(pair => !excluded.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        evidence["presence"] = presence;
        Dictionary<string, EvidenceValue> actors = new() { ["attacker"] = new EvidenceText(attacker), ["target"] = new EvidenceText(target) };
        if (attackerId is not null) actors["attacker_id"] = new EvidenceInteger(attackerId.Value);
        if (structuredV3 && Id(damage.Get("attacker_id")) == null)
            actors["attacker_from_owner"] = new EvidenceBoolean(true);
        if (targetId is not null) actors["target_id"] = new EvidenceInteger(targetId.Value);
        var blackboards = Make(
            ("dynamic", (dynamicBb.GetValueOrDefault(inst) ?? []).Select(row => Make(("action_id", row.Action), ("value", row.Value))).ToArray()),
            ("calculation", (calcBb.GetValueOrDefault(inst) ?? []).Select(row => Make(("action_id", row.Action), ("key", row.Key), ("value", row.Value))).ToArray()));
        // Capture takes ownership of all containers below. Do not first deep-copy
        // the decoded evidence through Make only to copy it again during projection.
        var data = new EvidenceObject(new Dictionary<string, EvidenceValue>
        {
            ["hit_seq"] = new EvidenceInteger(hitSeq), ["actors"] = new EvidenceObject(actors),
            ["action"] = new EvidenceObject(action), ["amounts"] = new EvidenceObject(amounts),
            ["blackboards"] = blackboards, ["evidence"] = new EvidenceObject(evidence),
        });
        var payload = TraceModel.Compact(data, source, null);
        return new(++structuredEventSequence, ts, "damage", payload, source,
            e.Get("client_tick_tms") is EvidenceInteger tick && tick.Value >= long.MinValue && tick.Value <= long.MaxValue ? (long)tick.Value : null);
    }
}
