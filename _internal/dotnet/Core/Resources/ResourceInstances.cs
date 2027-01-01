using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Report rows are split when the observed modifiers of one live instance change.
// Its resource starts once. Only the last observation can carry the final removal.
internal sealed class ResourceInstances
{
    private readonly Dictionary<int, EvidenceObject> updates = [];
    private readonly Dictionary<int, int> original = [];

    internal ResourceInstances(IReadOnlyList<EvidenceObject> records)
    {
        foreach (var row in records)
            if (row.Get("snapshot_update") is EvidenceBoolean { Value: true } && Tracked(Text(row, "event_key")))
                updates[(int)Number(row, "line_no")] = row;
    }

    internal int Original(int line) => original.GetValueOrDefault(line, line);

    internal bool SameBindings(ResourceInstances other) => original.Count == other.original.Count &&
        original.All(pair => other.Original(pair.Key) == pair.Value);

    internal EvidenceObject First(EvidenceObject row, ResourceClock clock)
    {
        var line = (int)Number(row, "line_no");
        var last = row;
        while (Number(last,"snapshot_end_line_no") is > 0 and <= int.MaxValue &&
               updates.TryGetValue((int)Number(last,"snapshot_end_line_no"), out var next))
        {
            var nextLine = (int)Number(next, "line_no");
            if (nextLine <= Number(last, "line_no") || clock.Session(line) != clock.Session(nextLine) ||
                Text(row,"uid") is "" or "4294967295" || Text(row,"uid") != Text(next,"uid") ||
                Text(row,"event_key") != Text(next,"event_key") ||
                Text(row,"target_actor_id") != Text(next,"target_actor_id") ||
                Text(row,"source_character_key") != Text(next,"source_character_key")) break;
            original[nextLine] = line;
            last = next;
        }
        if (ReferenceEquals(row, last)) return row;
        var fields = new Dictionary<string, EvidenceValue>(row.Fields);
        foreach (var key in Boundary) fields[key] = last.Get(key);
        return new(fields);
    }

    private static readonly string[] Boundary = ["end_line_no", "end_ts_ms", "end_is_observation_boundary",
        "snapshot_end_line_no", "snapshot_end_ts_ms"];
}
