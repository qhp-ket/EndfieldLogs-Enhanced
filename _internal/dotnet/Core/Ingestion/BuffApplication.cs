using EndfieldLogs.Core.Events;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Ingestion;

/// <summary>One AddBuff or one CreateBuff detail. Instance state and packet proof are distinct views of it.</summary>
public static class BuffApplication
{
    public static Dictionary<string, double> Blackboard(EvidenceObject data)
    {
        Dictionary<string, double> values = new(StringComparer.Ordinal);
        if (data.Get("initial_blackboard") is EvidenceArray board)
        {
            foreach (var pair in board.Items)
            {
                if (pair is not EvidenceArray { Items: [EvidenceText key, var raw] })
                    throw new InvalidDataException("Invalid BUFF blackboard entry");
                if (raw is not EvidenceObject row) continue;
                var value = SkillWire.Number(row.Get("float_value")) ?? SkillWire.Number(row.Get("numeric_value")) ?? SkillWire.Number(row.Get("value"));
                if (value is double number) values[key.Value] = number;
            }
        }
        else if (data.Get("origin") is EvidenceObject && data.Get("assigned_items") is EvidenceArray assigned)
        {
            foreach (var row in assigned.Items.OfType<EvidenceObject>())
            {
                var key = row.Get("target_key") is EvidenceText { Value.Length: > 0 } target ? target : row.Get("input_value_key") as EvidenceText;
                if (key is { Value.Length: > 0 } && SkillWire.Number(row.Get("numeric_value")) is double value) values[key.Value] = value;
            }
        }
        return values;
    }

    private static EvidenceValue Template(EvidenceObject data) => data.Get("template") is EvidenceText text ? text : new EvidenceText("unknown_buff");
    public static EvidenceValue Identifier(EvidenceObject data, string key)
    {
        if (data.Fields.TryGetValue(key, out var value)) return value;
        return data.Get("buff_template_id") is EvidenceObject id
            ? id.Get(key == "buff_num_id" ? "int_id" : "str_id") : EvidenceNull.Value;
    }

    public static EvidenceObject Creation(BattleEvent item)
    {
        var data = item.Data;
        var action = data.Get("origin") as EvidenceObject;
        Dictionary<string, EvidenceValue> fields = new()
        {
            ["schemaVersion"] = new EvidenceInteger(1), ["buffUid"] = data.Get("buff_inst_id"),
            ["buffTemplate"] = Template(data), ["sourceActorId"] = data.Get("source_actor_id"), ["targetActorId"] = data.Get("target_id"),
            ["sessionId"] = item.Source.Get("session_id"), ["operationSeq"] = item.Source.Get("operation_seq"),
            ["operationOwnerId"] = item.Source.Get("owner_id"), ["operationGeneration"] = item.Source.Get("generation"),
            ["generationScope"] = new EvidenceText("operation_owner"),
            ["sourceEvent"] = new EvidenceText(action == null ? "BattleOpAddBuff" : "BattleOpTriggerAction"),
            ["buffNumId"] = Identifier(data, "buff_num_id"), ["buffId"] = Identifier(data, "buff_id"),
            ["buffTemplateId"] = data.Get("buff_template_id"), ["assignedItems"] = data.Get("assigned_items"),
            ["isNewInstance"] = EvidenceNull.Value, ["priorUidObserved"] = new EvidenceBoolean(data.Get("prior_uid_observed") is EvidenceBoolean { Value: true }),
            ["observationKind"] = new EvidenceText("creation_or_refresh"), ["enhanceMultiplier"] = EvidenceNull.Value,
        };
        if (action != null)
        {
            fields["actionId"] = action.Get("action_id"); fields["triggerType"] = action.Get("trigger_type");
            fields["creationActionType"] = action.Get("action_type"); fields["creationActionRuntimeCase"] = action.Get("runtime_case");
        }
        return new(fields);
    }

    public static EvidenceObject? Origin(BattleEvent item)
    {
        var data = item.Data;
        if (data.Get("origin") is not EvidenceObject origin) return null;
        return BuffEvidence.Object(("schemaVersion", new EvidenceInteger(1)), ("buffUid", data.Get("buff_inst_id")),
            ("buffTemplate", data.Get("reported_template") is EvidenceText reported ? reported : Template(data)),
            ("sourceActorId", data.Get("source_actor_id")), ("targetActorId", data.Get("target_id")),
            ("environmentType", origin.Get("environment_type")), ("ownerType", origin.Get("owner_type")),
            ("environmentInstId", origin.Get("environment_inst_id")), ("templateStrId", origin.Get("template_str_id")),
            ("templateIntId", origin.Get("template_int_id")), ("actionId", origin.Get("action_id")),
            ("operationSeq", item.Source.Get("operation_seq")), ("triggerType", origin.Get("trigger_type")));
    }

    internal static void Reduce(BattleEvent item, BuffInstanceState buffs)
    {
        StructuredBuff.Validate(item);
        if (item.Data.Get("remaining_layers") is not EvidenceInteger { Value: var count } || count < 1 ||
            item.Data.Get("reduce_layer") is not EvidenceInteger { Value: var reduced } || reduced < 1 ||
            count + reduced > AttachmentTemplate.Capacity || item.Data.Get("template") is not EvidenceText template ||
            AttachmentTemplate.Element(template.Value) == null)
            throw new InvalidDataException("Invalid attachment reduction");
        // This is neither a new snapshot nor a full removal.
        buffs.PendingRecord = null;
    }

    // A named application to the shared placeholder is useful layer evidence.
    // It has no bindable UID, so a failed persistent-instance lookup is expected.
    internal static bool NamedPlaceholder(EvidenceObject data, IReadOnlyDictionary<string, string>? numbers = null) =>
        data.Get("template") is EvidenceText template && AttachmentTemplate.Element(template.Value) != null &&
        ExplicitPlaceholder(data, numbers);

    internal static bool ExplicitPlaceholder(EvidenceObject data, IReadOnlyDictionary<string, string>? numbers = null)
    {
        if (data.Get("buff_inst_id") is not EvidenceText { Value: "4294967295" } ||
            data.Get("template") is not EvidenceText { Value.Length: > 0 } template ||
            !BuffInstanceState.ValidPacketId(data.Get("target_id"))) return false;
        var literal = Identifier(data, "buff_id") as EvidenceText;
        if (literal is { Value.Length: > 0 } && literal.Value != template.Value) return false;
        if (Identifier(data, "buff_num_id") is not EvidenceInteger { Value.Sign: > 0 } number)
            return literal?.Value == template.Value;
        return numbers == null || !numbers.TryGetValue(PythonDisplay.String(number), out var known) || known == template.Value;
    }

    internal static EvidenceObject? GrantOrigin(EvidenceObject data) =>
        data.Get("origin") is EvidenceObject origin ? BuffEvidence.Object(
            ("environmentType", origin.Get("environment_type")), ("environmentInstId", origin.Get("environment_inst_id")),
            ("templateIntId", origin.Get("template_int_id")), ("templateStrId", origin.Get("template_str_id"))) : null;

    internal static void Accept(BattleEvent item, int line, BuffInstanceState buffs, BuffPacketObservations packets,
        IReadOnlyDictionary<string, string> squad)
    {
        StructuredBuff.Validate(item);
        var data = item.Data;
        buffs.PendingRecord = null;
        var grantInfo = item.Grant;
        if (grantInfo.StartsInstance)
        {
            // The actor's instance can be known before a human-readable label is emitted.
            // Resolve only from an explicit squad mapping, never the operation owner.
            var source = grantInfo.Actor is { } actor &&
                (data.Get("source") is EvidenceNull || data.Get("source") is EvidenceText label && label.Value == "id_" + actor)
                ? squad.GetValueOrDefault(actor) : null;
            StructuredBuff.Lifecycle(item, line, buffs, data, source);
            var values = Blackboard(data);
            if (values.Count != 0)
                buffs.ObserveBlackboard(values.ToDictionary(pair => pair.Key, pair => SkillWire.ProjectedNumber(new EvidenceReal(pair.Value))));
        }
        if (NamedPlaceholder(data, buffs.Numbers) && BuffInstanceState.ValidPacketId(data.Get("source_actor_id")))
        {
            // A placeholder is evidence for this grant only. Never bind it to the active UID table.
            if (buffs.PendingRecord is { ObservationOnly: true } grant && grant.LineNumber == line)
                grant.GrantOrigin = GrantOrigin(data);
            return;
        }
        packets.Observe("buff_creation", Creation(item), line, item.CapturedAtMs);
        if (Origin(item) is { } origin) packets.Observe("buff_origin", origin, line, item.CapturedAtMs);
    }
}
