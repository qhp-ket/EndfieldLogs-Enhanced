using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Events;

// Business fields which can be supplied by the operation. Explicit observations
// take precedence even when they disagree with the operation.
internal static class EventContext
{
    private static readonly Dictionary<string, string> Context = new()
    {
        ["session_id"] = "session_id", ["operation_seq"] = "operation_seq", ["operation_owner_id"] = "owner_id",
        ["operation_generation"] = "generation", ["client_tick_ms"] = "client_tick_ms", ["generation"] = "generation",
    };
    private static readonly Dictionary<string, string[]> ObservationContext = new()
    {
        ["buff_creation"] = ["session_id", "operation_seq", "operation_owner_id", "operation_generation"],
        ["buff_origin"] = ["operation_seq"],
        ["buff_enable"] = ["operation_seq", "client_tick_ms", "generation"],
        ["buff_keyword"] = ["session_id", "operation_seq", "client_tick_ms", "generation"],
        ["blackboard_dynamic"] = ["session_id", "operation_seq", "operation_owner_id", "generation", "client_tick_ms"],
        ["buff_attribute_refresh"] = ["session_id", "operation_seq", "operation_owner_id", "generation", "client_tick_ms"],
        ["blackboard_skill_setting"] = ["session_id", "operation_seq", "operation_owner_id", "generation", "client_tick_ms"],
        ["ink_release"] = ["session_id", "operation_seq", "client_tick_ms"],
    };
    internal static readonly Dictionary<string, string> RootContext = new()
    { ["operation_seq"] = "operation_seq", ["client_tick_ms"] = "client_tick_ms", ["packet_session_id"] = "session_id" };

    private static readonly Dictionary<string, Dictionary<string, string>> Maps = ObservationContext
        .ToDictionary(pair => pair.Key, pair => pair.Value.ToDictionary(key => key, key => Context[key]));
    private static readonly Dictionary<string, string> Empty = new();
    internal static Dictionary<string, string> Observation(string? type) => Maps.GetValueOrDefault(type ?? "") ?? Empty;

    internal static EvidenceObject Expand(BattleEvent item)
    {
        var data = item.Data;
        if (data.Get("observation") is not EvidenceObject && item.Type is not ("skill_cast" or "atb" or "poise" or "entity_value" or "ability_spawn"
            or "blackboard_calculation" or "blackboard_modify" or "blackboard_preset" or "clock_tick" or "battle_timer" or "battle_phase" or "buff_unresolved")) return data;
        EvidenceObject Fill(EvidenceObject row, Dictionary<string, string> mapping)
        {
            Dictionary<string, EvidenceValue>? copy = null;
            foreach (var (key, common) in mapping)
            {
                if (row.Fields.ContainsKey(key)) continue;
                EvidenceValue? value = common == "client_tick_ms" && item.ClientTickMs is long tick
                    ? new EvidenceInteger(tick) : item.Source.Fields.GetValueOrDefault(common);
                if (value != null) (copy ??= row.Fields.ToDictionary())[key] = value;
            }
            return copy == null ? row : new(copy);
        }
        if (item.Type == "buff_unresolved" && data.Get("origin") is EvidenceObject origin)
        {
            var fields = data.Fields.ToDictionary();
            foreach (var name in new[] { "action_id", "trigger_type" })
                if (origin.Fields.TryGetValue(name, out var value)) fields.TryAdd(name, value);
            data = new(fields);
        }
        var result = Fill(data, RootContext);
        if (data.Get("observation") is not EvidenceObject observation) return result;
        var expanded = Fill(observation, Observation(item.Type));
        return ReferenceEquals(expanded, observation) ? result :
            new(new Dictionary<string, EvidenceValue>(result.Fields) { ["observation"] = expanded });
    }
}
