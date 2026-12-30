using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

/// <summary>
/// Volume-local, typed, immutable field sets. A reference substitutes fields, never
/// occurrences. No recursive interpretation of arbitrary payloads or debug keys.
/// </summary>
internal sealed class TraceV3Blocks
{
    private const int MaxEntries = 2048;
    private const int MaxLength = 4096;
    private const int MaxKeyChars = 1 << 20;
    private sealed class Block(string kind, params string[] names)
    {
        public readonly string Kind = kind;
        public readonly string Reference = kind + "_ref";
        public readonly string[] Names = names;
        public readonly Dictionary<string, int> Keys = new(StringComparer.Ordinal);
        public readonly List<EvidenceObject> Values = [];
        public int KeyChars, Written;
    }

    private readonly Block buff = new("buff", "template", "buff_id", "buff_num_id", "buff_template_id");
    private readonly Block actors = new("actors", "owner", "source");
    private readonly Block assignment = new("assignment", "initial_blackboard", "assigned_items");
    private readonly Block trigger = new("trigger", "action_id", "action_type", "runtime_case", "trigger_type",
        "environment_type", "owner_type", "template_int_id", "template_str_id", "template_id_case", "operation_payload_case");
    private readonly Block dynamic = new("dynamic", "schema_version", "action_id", "action_type", "action_runtime_case",
        "trigger_type", "operation_payload_case", "template_id_case", "template_type", "template_int_id", "template_str_id", "owner_type");
    private readonly Block skill = new("skill", "owner", "skill");
    private readonly Block cast = new("cast", "skill", "skill_source", "binding");
    private readonly Block caster = new("caster", "owner", "owner_id", "source_actor_id");
    private readonly Block hit = new("hit", "action_id", "skill", "template_type", "skill_level",
        "template_int_id", "template_str_id", "original_template_int_id", "original_template_type", "original_template_str_id", "damage_unit_index");
    private readonly Block combatants = new("combatants", "actors");
    private readonly Block modifiers = new("modifiers", "modifier_args");
    private readonly Block boards = new("boards", "blackboards");
    private readonly Block proof = new("proof", "presence", "damage_absorb_info", "battle_report_info", "processor_debug_args");

    private Block Find(string kind) => kind switch
    {
        "buff" => buff, "actors" => actors, "assignment" => assignment, "trigger" => trigger,
        "dynamic" => dynamic, "skill" => skill, "cast" => cast, "caster" => caster, "hit" => hit, "proof" => proof,
        "combatants" => combatants, "modifiers" => modifiers, "boards" => boards,
        _ => throw new InvalidDataException("Unknown trace field definition"),
    };

    internal void Define(EvidenceObject row)
    {
        var block = Find((row.Get("kind") as EvidenceText)?.Value ?? "");
        if (row.Get("ref") is not EvidenceInteger reference || reference.Value != block.Values.Count + 1 ||
            block.Values.Count >= MaxEntries || row.Get("fields") is not EvidenceObject { Fields.Count: > 0 } fields ||
            fields.Fields.Keys.Any(name => !block.Names.Contains(name)))
            throw new InvalidDataException("Invalid trace field definition");
        var key = PythonSortedJson.Serialize(fields, compact: true);
        if (key.Length > MaxLength || block.KeyChars + key.Length > MaxKeyChars ||
            !block.Keys.TryAdd(key, block.Values.Count + 1))
            throw new InvalidDataException("Duplicate or oversized trace field definition");
        block.KeyChars += key.Length;
        block.Values.Add(fields);
    }

    private static EvidenceObject Replace(EvidenceObject row, Block block, Action<EvidenceObject>? emit)
    {
        if (row.Fields.TryGetValue(block.Reference, out var raw))
        {
            if (emit != null || raw is not EvidenceInteger reference || reference.Value < 1 || reference.Value > block.Values.Count ||
                block.Names.Any(row.Fields.ContainsKey))
                throw new InvalidDataException("Invalid or conflicting " + block.Reference);
            var original = block.Values[(int)reference.Value - 1];
            // Retain canonical key ordering for embedded packet observations.
            return new(row.Fields.Where(pair => pair.Key != block.Reference).Concat(original.Fields)
                .OrderBy(pair => pair.Key, StringComparer.Ordinal).ToDictionary());
        }
        if (emit == null) return row;
        Dictionary<string, EvidenceValue>? selected = null;
        foreach (var name in block.Names)
            if (row.Fields.TryGetValue(name, out var value)) (selected ??= [])[name] = value;
        if (selected == null) return row;
        var fields = new EvidenceObject(selected);
        // Compare exact canonical JSON, including absent vs null, integer vs real,
        // signed zero, array order and duplicate assignments. A full table falls
        // back to ordinary inline data and does not invalidate earlier references.
        var key = PythonSortedJson.Serialize(fields, compact: true);
        if (key.Length is < 32 or > MaxLength) return row;
        if (!block.Keys.TryGetValue(key, out var index))
        {
            if (block.Keys.Count >= MaxEntries || block.KeyChars + key.Length > MaxKeyChars) return row;
            block.Keys.Add(key, 0);
            block.KeyChars += key.Length;
            return row; // single-use evidence needs no definition
        }
        if (index == 0)
        {
            // The writer only needs the key and its number. Retaining the source
            // objects would pin application evidence for the rest of the volume.
            index = ++block.Written;
            block.Keys[key] = index;
            emit(new(new Dictionary<string, EvidenceValue>
            {
                ["type"] = new EvidenceText("definition"), ["kind"] = new EvidenceText(block.Kind),
                ["ref"] = new EvidenceInteger(index), ["fields"] = fields,
            }));
        }
        var result = row.Fields.ToDictionary();
        foreach (var name in selected.Keys) result.Remove(name);
        result[block.Reference] = new EvidenceInteger(index);
        return new(result);
    }

    internal EvidenceObject Transform(EvidenceObject envelope, Action<EvidenceObject>? emit = null)
    {
        if (envelope.Get("data") is not EvidenceObject data) return envelope;
        var result = data;
        void Nested(string field, Block block)
        {
            if (result.Get(field) is not EvidenceObject child) return;
            var updated = Replace(child, block, emit);
            if (ReferenceEquals(child, updated)) return;
            var fields = result.Fields.ToDictionary();
            fields[field] = updated;
            result = new(fields);
        }
        switch ((envelope.Get("type") as EvidenceText)?.Value)
        {
            case "buff_apply":
            case "buff_reduce":
            case "buff_end":
                result = Replace(Replace(Replace(result, buff, emit), actors, emit), assignment, emit);
                Nested("origin", trigger);
                break;
            case "blackboard_dynamic":
            case "blackboard_skill_setting":
            case "buff_attribute_refresh":
                Nested("observation", dynamic);
                goto case "blackboard_calculation";
            case "blackboard_calculation":
            case "blackboard_modify":
            case "blackboard_preset":
                result = Replace(result, skill, emit);
                break;
            case "skill_cast":
                result = Replace(Replace(result, cast, emit), caster, emit);
                break;
            case "damage":
                result = Replace(Replace(result, combatants, emit), boards, emit);
                Nested("action", hit);
                Nested("evidence", proof);
                Nested("evidence", modifiers);
                break;
            case "entity_stats":
            case "entity_attributes":
                result = Attributes(data, emit != null);
                break;
        }
        if (ReferenceEquals(data, result)) return envelope;
        var updated = envelope.Fields.ToDictionary();
        updated["data"] = result;
        return new(updated);
    }

    private static EvidenceObject Attributes(EvidenceObject data, bool encode)
    {
        if (data.Fields.ContainsKey("attribute_rows") && (encode || data.Fields.ContainsKey("attributes")))
            throw new InvalidDataException("Conflicting trace attribute columns");
        var from = encode ? "attributes" : "attribute_rows";
        if (!data.Fields.TryGetValue(from, out var raw)) return data;
        if (raw is not EvidenceArray attributes)
        {
            if (encode) return data;
            throw new InvalidDataException("Expected attribute rows");
        }
        var rows = new EvidenceValue[attributes.Items.Count];
        for (var i = 0; i < rows.Length; i++)
        {
            if (encode)
            {
                if (attributes.Items[i] is not EvidenceObject { Fields.Count: 3 } row ||
                    !row.Fields.TryGetValue("attr_type", out var id) || !row.Fields.TryGetValue("basic_value", out var baseline) ||
                    !row.Fields.TryGetValue("value", out var current)) return data;
                rows[i] = new EvidenceArray([id, baseline, current]);
            }
            else if (attributes.Items[i] is EvidenceArray { Items: [var type, var basic, var value] })
                rows[i] = new EvidenceObject(new Dictionary<string, EvidenceValue> { ["attr_type"] = type, ["basic_value"] = basic, ["value"] = value });
            else throw new InvalidDataException("Invalid trace attribute row");
        }
        var fields = data.Fields.ToDictionary();
        fields.Remove(from);
        fields[encode ? "attribute_rows" : "attributes"] = new EvidenceArray(rows);
        return new(fields);
    }
}
