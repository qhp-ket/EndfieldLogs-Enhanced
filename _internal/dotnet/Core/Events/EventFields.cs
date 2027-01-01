using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Events;

/// <summary>Native values and shared operation context, independent of legacy formatting.</summary>
public static class EventFields
{
    internal static readonly HashSet<string> Identities = new(["attacker_id", "target_id", "event_inst_id", "event_owner_id", "part_inst_id", "buff_inst_id", "entity_id", "object_id", "weapon_id", "gem_id", "gem_weapon_id", "owner_id", "skill_inst_id", "source_actor_id", "operation_owner_id", "environment_inst_id", "projectile_id", "game_inst_id", "game_unique_id", "interactive_obj_id", "npc_proxy_id", "npc_obj_id", "battle_inst_id"], StringComparer.Ordinal);
    internal static readonly HashSet<string> OpaqueFields = new(["bb", "debug", "debug_args", "processor_debug_args", "invalid_fields", "normalization_errors", "initial_blackboard", "assignment_extra"], StringComparer.Ordinal);
    private static readonly HashSet<string> Integers = new(["operation_seq", "operation_generation", "generation", "client_tick_ms",
        "tick_ms", "client_ts", "server_ts", "logical_ts", "message_id", "hit_seq", "detail_index", "action_id", "skill_level",
        "template_int_id", "original_template_int_id", "damage_unit_index", "char_level", "weapon_lv", "slot", "potential", "refine", "breakthrough"], StringComparer.Ordinal);
    private static EvidenceObject TypedFields(EvidenceObject data)
    {
        var errors = data.Get("normalization_errors") is EvidenceArray previous ? previous.Items.ToList() : [];
        Dictionary<string, EvidenceValue> NormalizeFields(EvidenceObject row, string path)
        {
            var fields = row.Fields.ToDictionary();
            foreach (var key in fields.Keys.Where(Integers.Contains).Order(StringComparer.Ordinal).ToArray())
            {
                var value = fields[key];
                if (value is EvidenceNull or EvidenceInteger) continue;
                if (value is EvidenceText text && Regex.IsMatch(text.Value, @"\A[+-]?[0-9]+\z"))
                    fields[key] = new EvidenceInteger(BigInteger.Parse(text.Value, CultureInfo.InvariantCulture));
                else
                {
                    errors.Add(new EvidenceObject(new Dictionary<string, EvidenceValue> {
                        ["path"] = new EvidenceText(path + "/" + key), ["status"] = new EvidenceText("invalid_integer"), ["raw"] = value }));
                    fields[key] = EvidenceNull.Value;
                }
            }
            return fields;
        }
        var root = NormalizeFields(data, "");
        foreach (var key in new[] { "observation", "action" })
            if (data.Get(key) is EvidenceObject row) root[key] = new EvidenceObject(NormalizeFields(row, "/" + key));
        if (errors.Count > 0) root["normalization_errors"] = new EvidenceArray(errors);
        return new(root);
    }
    public static EvidenceValue Normalize(EvidenceValue value, bool identity = false)
    {
        List<EvidenceValue> errors = [];
        var result = Normalize(value, identity, errors, "");
        if (errors.Count > 0 && result is EvidenceObject obj)
        {
            var fields = obj.Fields.ToDictionary(); fields["normalization_errors"] = new EvidenceArray(errors); return new EvidenceObject(fields);
        }
        return result;
    }
    private static EvidenceValue Normalize(EvidenceValue value, bool identity, List<EvidenceValue> errors, string path, bool opaque = false)
    {
        if (identity && value is not EvidenceNull && value is not EvidenceInteger { Value.Sign: >= 0 }
            && !(value is EvidenceText textValue && textValue.Value.Length > 0 && textValue.Value.All(unit => unit is >= '0' and <= '9')))
            errors.Add(new EvidenceObject(new Dictionary<string, EvidenceValue>
            { ["path"] = new EvidenceText(path), ["status"] = new EvidenceText("invalid_identity"), ["raw"] = Normalize(value, false, [], path, opaque: true) }));
        if (identity) return value switch
        {
            EvidenceInteger { Value.Sign: >= 0 } number => new EvidenceText(number.Value.ToString(CultureInfo.InvariantCulture)),
            EvidenceText text when text.Value.Length > 0 && text.Value.All(unit => unit is >= '0' and <= '9')
                => new EvidenceText(System.Numerics.BigInteger.Parse(text.Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)),
            _ => EvidenceNull.Value,
        };
        return value switch
        {
            EvidenceReal number when !double.IsFinite(number.Value) => new EvidenceObject(new Dictionary<string, EvidenceValue>
                { ["number_status"] = new EvidenceText(double.IsNaN(number.Value) ? "nan" : number.Value > 0 ? "positive_infinity" : "negative_infinity") }),
            EvidenceObject obj => new EvidenceObject(obj.Fields.ToDictionary(pair => pair.Key,
                pair => Normalize(pair.Value, !opaque && Identities.Contains(pair.Key), errors, path + "/" + pair.Key,
                    opaque || OpaqueFields.Contains(pair.Key)), StringComparer.Ordinal)),
            EvidenceArray array => new EvidenceArray(array.Items.Select((child, index) => Normalize(child, false, errors, path + "/" + index, opaque)).ToArray()),
            _ => value,
        };
    }
    public static EvidenceObject Prepare(EvidenceObject input) => TypedFields((EvidenceObject)Normalize(input));
}
