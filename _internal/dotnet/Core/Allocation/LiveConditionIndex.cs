using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Allocation;

// Private to a serialized summary ledger. Replace observations in their existing
// slots, preserving duplicate uids and packet order. A key change rebuilds only
// the suffix. Never retain mutable input provided by a public calculation.
internal sealed class LiveConditionIndex
{
    private sealed class Grouping(string field)
    {
        internal readonly Dictionary<string, IReadOnlyList<EvidenceObject>> Groups = new(StringComparer.Ordinal);
        private readonly List<(string Key, int Slot)> offsets = [];

        internal bool Replace(int index, EvidenceObject row)
        {
            var (key, slot) = offsets[index];
            if (key != Key(row)) return false;
            ((List<EvidenceObject>)Groups[key])[slot] = row;
            return true;
        }

        internal void Truncate(int count)
        {
            for (var i = offsets.Count - 1; i >= count; i--)
            {
                var (key, slot) = offsets[i];
                ((List<EvidenceObject>)Groups[key]).RemoveAt(slot);
                if (slot == 0) Groups.Remove(key);
            }
            offsets.RemoveRange(count, offsets.Count - count);
        }

        internal void Append(EvidenceObject row)
        {
            var key = Key(row);
            if (!Groups.TryGetValue(key, out var values)) Groups.Add(key, values = new List<EvidenceObject>());
            offsets.Add((key, values.Count));
            ((List<EvidenceObject>)values).Add(row);
        }

        private string Key(EvidenceObject row) => CatalogValues.Text(CatalogValues.Or(row.Get(field), new EvidenceText("")));
    }

    private readonly Grouping uid = new("uid"), actor = new("target_actor_id");
    private readonly List<EvidenceObject> previous = [];
    internal Dictionary<string, IReadOnlyList<EvidenceObject>> ByUid => uid.Groups;
    internal Dictionary<string, IReadOnlyList<EvidenceObject>> ByActor => actor.Groups;

    internal void Update(IReadOnlyList<EvidenceObject> records)
    {
        var i = 0;
        for (; i < previous.Count && i < records.Count; i++)
        {
            var row = records[i];
            if (ReferenceEquals(previous[i], row)) continue;
            if (!uid.Replace(i, row) || !actor.Replace(i, row)) break;
            previous[i] = row;
        }
        if (i < previous.Count)
        {
            uid.Truncate(i);
            actor.Truncate(i);
            previous.RemoveRange(i, previous.Count - i);
        }
        for (; i < records.Count; i++)
        {
            var row = records[i];
            uid.Append(row);
            actor.Append(row);
            previous.Add(row);
        }
    }
}
