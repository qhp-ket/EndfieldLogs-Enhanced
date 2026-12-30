using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.Tracing;

internal static partial class CaptureReplay
{
    // Compare only at a connection change, never two actions within a session.
    private static bool Matches(Queue<Frame> previous, List<Frame> replay, Frame following)
    {
        var first = replay[0].Operation;
        var suffix = previous.SkipWhile(row => row.Operation != first).ToArray();
        if (suffix.Length == 0 || suffix[0].Session == replay[0].Session) return false;
        var prior = suffix.GroupBy(row => row.Operation).OrderBy(group => group.Key).ToArray();
        var next = replay.GroupBy(row => row.Operation).OrderBy(group => group.Key).ToArray();
        if (prior.Length < 2 || prior.Length != next.Length || !Ordered(suffix) || !Ordered(replay)) return false;
        bool hit = false;
        for (var i = 0; i < prior.Length; i++)
        {
            if (prior[i].Key != first + i || next[i].Key != prior[i].Key) return false;
            if (!BlackboardsAgree(prior[i], next[i])) return false;
            var a = Observations(prior[i]);
            var b = Observations(next[i]);
            if (a.Length != b.Length || a.Length == 0) return false;
            for (var j = 0; j < a.Length; j++)
            {
                if (!Same(a[j], b[j])) return false;
                if (IsHit(a[j])) hit = true;
            }
        }
        // The operation counter alone is reusable on another connection.
        return hit && Tick(suffix[0]) is { Sign: > 0 } start && Tick(suffix[^1]) is { } end &&
            end > start && Tick(following) >= end;
    }

    private static bool IsHit(Frame frame)
    {
        if (frame.Event == null)
            return frame.Data.Get("action") is EvidenceObject action && action.Get("damage_action") is EvidenceObject damage &&
                TraceData.Id(damage.Get("attacker_id")) != null && damage.Get("details") is EvidenceArray details &&
                details.Items.OfType<EvidenceObject>().Any(hit => TraceData.Id(hit.Get("target_id")) != null &&
                    hit.Get("value") is EvidenceInteger or EvidenceReal);
        return frame.Event.Type == "damage" && frame.Data.Get("actors") is EvidenceObject actors &&
            TraceData.Id(actors.Get("attacker_id")) != null && TraceData.Id(actors.Get("target_id")) != null &&
            frame.Data.Get("amounts") is EvidenceObject amounts && amounts.Get("value") is EvidenceInteger or EvidenceReal;
    }

    private static bool Ordered(IEnumerable<Frame> rows)
    {
        // Clock samples can be emitted while the previous operation's BUFFs are
        // pending. Check the sample against its own operation, not disk adjacency.
        var actions = rows.Where(row => row.Event?.Type != "clock_tick");
        return actions.Zip(actions.Skip(1)).All(pair => pair.First.Operation <= pair.Second.Operation);
    }

    private static System.Numerics.BigInteger? Tick(Frame row) => row.Event?.ClientTickMs is { } tick ? tick :
        (row.Data.Get("client_tick_tms") as EvidenceInteger ?? row.Data.Get("tick_ms") as EvidenceInteger)?.Value;

    private static bool BlackboardsAgree(IEnumerable<Frame> previous, IEnumerable<Frame> incoming)
    {
        // In v2 an AddBuff can carry values only in the separate blackboard.
        // A newly supplied or changed value must never be dropped with a replay.
        foreach (var row in incoming)
            if (row.Event?.Type == "buff_blackboard" &&
                !previous.Any(old => old.Event?.Type == "buff_blackboard" && Exact(old.Data, row.Data))) return false;
        return true;
    }

    private static Frame[] Observations(IEnumerable<Frame> group)
    {
        // A rebuilt mapping or v2 lifecycle snapshot can differ after the bridge
        // resets. Its originating action must still be present in this operation.
        var rows = group.ToArray();
        return rows.Where(row => row.Event?.Type switch
        {
            "buff_start" or "buff_blackboard" => !rows.Any(other => other.Event?.Type == "buff_creation" &&
                other.Data.Get("observation") is EvidenceObject creation &&
                creation.Get("buff_inst_id").Equals(row.Data.Get("buff_inst_id"))),
            "actor_mapping" => !rows.Any(other => other.Event?.Type == "damage" &&
                other.Data.Get("actors") is EvidenceObject actors && actors.Get("attacker_id").Equals(row.Data.Get("entity_id"))),
            _ => true,
        }).ToArray();
    }

    private static bool Same(Frame a, Frame b)
    {
        var type = a.Event?.Type;
        if (type != b.Event?.Type || Tick(a) == null || Tick(a) != Tick(b)) return false;
        if (a.Event != null && !Exact(Except(a.Event.Source, "session_id"), Except(b.Event!.Source, "session_id"))) return false;
        if (type == null && Conflict(a.Data, b.Data, "level")) return false;
        if (type == "skill_cast" && (Conflict(a.Data, b.Data, "source_actor_id") ||
            Conflict(a.Data, b.Data, "binding") || Conflict(a.Data, b.Data, "skill"))) return false;
        if (type == "damage" && a.Data.Get("action") is EvidenceObject before &&
            b.Data.Get("action") is EvidenceObject after && Conflict(before, after, "skill_level")) return false;
        if (type == "damage" && a.Data.Get("actors") is EvidenceObject old && b.Data.Get("actors") is EvidenceObject current)
        {
            foreach (var field in new[] { "target", "attacker" })
                if (old.Get(field) is EvidenceText x && current.Get(field) is EvidenceText y && x != y &&
                    x.Value != "?" && y.Value != "?" && x.Value != "id_" + TraceData.S(old.Get(field + "_id")) &&
                    y.Value != "id_" + TraceData.S(current.Get(field + "_id"))) return false;
        }
        return Exact(Observed(a), Observed(b));
    }

    private static bool Conflict(EvidenceObject a, EvidenceObject b, string key) =>
        a.Get(key) is not EvidenceNull && b.Get(key) is not EvidenceNull && !Exact(a.Get(key), b.Get(key));

    // Exclude generated line numbers and resolved labels, never instance IDs,
    // action arguments, detail order, observed amounts or modifier evidence.
    private static EvidenceObject Observed(Frame row)
    {
        var data = row.Data;
        switch (row.Event?.Type)
        {
            case null:
                return data.Get("type") is EvidenceText { Value: "BattleOpTriggerAction" }
                    ? Except(data, "timestamp_ms", "session_id", "level")
                    : Except(data, "timestamp_ms", "session_id");
            case "damage":
                data = Except(data, "hit_seq");
                data = WithoutNested(data, "actors", "attacker", "target");
                return WithoutNested(data, "action", "skill_level");
            case "buff_creation": return WithoutNested(data, "observation", "prior_uid_observed");
            case "buff_apply": return Except(data, "prior_uid_observed", "buff_seq", "owner", "source");
            case "buff_end": return Except(data, "buff_seq", "template", "template_status");
            case "skill_cast": return Except(data, "owner", "skill", "skill_source", "binding", "source_actor_id");
            case "blackboard_dynamic": case "blackboard_calculation": return Except(data, "owner");
            default: return data;
        }
    }

    private static EvidenceObject Except(EvidenceObject row, params string[] keys) =>
        new(row.Fields.Where(pair => !keys.Contains(pair.Key)).ToDictionary());

    private static EvidenceObject WithoutNested(EvidenceObject row, string field, params string[] keys)
    {
        if (row.Get(field) is not EvidenceObject nested) return row;
        var fields = row.Fields.ToDictionary();
        fields[field] = Except(nested, keys);
        return new(fields);
    }

    private static bool Exact(EvidenceValue a, EvidenceValue b) => (a, b) switch
    {
        (EvidenceObject x, EvidenceObject y) => x.Fields.Count == y.Fields.Count &&
            x.Fields.All(pair => y.Fields.TryGetValue(pair.Key, out var value) && Exact(pair.Value, value)),
        (EvidenceArray x, EvidenceArray y) => x.Items.Count == y.Items.Count &&
            x.Items.Zip(y.Items).All(pair => Exact(pair.First, pair.Second)),
        (EvidenceReal x, EvidenceReal y) => BitConverter.DoubleToInt64Bits(x.Value) == BitConverter.DoubleToInt64Bits(y.Value),
        _ => a.Equals(b),
    };
}
