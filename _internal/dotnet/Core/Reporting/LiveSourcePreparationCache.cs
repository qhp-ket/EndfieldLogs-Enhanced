using System.Runtime.CompilerServices;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Catalog;

namespace EndfieldLogs.Core.Reporting;

/// <summary>Reuse static annotations and overlay the current dynamic bindings separately.</summary>
internal sealed class LiveSourcePreparationCache
{
    private sealed record Entry(long? ModifierTime, EvidenceObject Record);
    private readonly ConditionalWeakTable<EvidenceObject, Entry> entries = new();
    private static readonly EvidenceArray EmptyEvents = (EvidenceArray)FrozenEvidence.Capture(new EvidenceArray([]));

    private object? last;
    private EvidenceObject[] preparedRows = [];
    internal long PreparedRows { get; private set; }

    private object? outputToken;
    private int[] dynamicIndices = [];

    internal IReadOnlyList<EvidenceObject> PrepareRows(IReadOnlyList<EvidenceObject> records, IReadOnlyDictionary<string, long> times,
        Dictionary<EvidenceObject, List<EvidenceValue>>? dynamicEvents = null)
    {
        var batch = records as LiveRows<EvidenceObject>;
        var append = batch?.Follows(last) == true;
        var unchanged = append && batch!.AppendedAt == records.Count && batch.Changed.Count == 0;
        var next = unchanged ? preparedRows : new EvidenceObject[records.Count];
        if (append && !unchanged) preparedRows.CopyTo(next, 0);
        foreach (var index in append ? batch!.Updates() : Enumerable.Range(0, records.Count))
        {
            var row = records[index];
            var uid = row.Get("uid") is EvidenceText text ? text.Value
                : CatalogValues.Text(CatalogValues.Or(row.Get("uid"), new EvidenceText("")));
            next[index] = Prepare(row, times.TryGetValue(uid, out var stamp) ? stamp : null);
            PreparedRows++;
        }
        last = batch?.Token;
        preparedRows = next;
        // Rebind dynamic events each time, including loss of an earlier binding.
        // Never write them into the cached static projection.
        var result = next;
        List<int> bound = [];
        if (dynamicEvents is { Count: > 0 })
        {
            result = next.ToArray();
            for (var i = 0; i < records.Count; i++)
            {
                if (!dynamicEvents.TryGetValue(records[i], out var events)) continue;
                bound.Add(i);
                var row = FrozenEvidence.OwnedMutableRoot(next[i]);
                ((Dictionary<string, EvidenceValue>)row.Fields)["dynamic_bb_events"] = new EvidenceArray(events);
                result[i] = row;
            }
        }
        var start = append ? batch!.AppendedAt : 0;
        var updates = append ? batch!.Changed.Concat(dynamicIndices).Concat(bound)
            .Where(i => i < start).Distinct().ToArray() : [];
        dynamicIndices = [.. bound];
        LiveRows<EvidenceObject> rows = new(result, append ? outputToken : null, start, updates);
        outputToken = rows.Token;
        return rows;
    }

    internal EvidenceObject Prepare(EvidenceObject source, long? modifierTime)
    {
        var frozen = FrozenEvidence.IsFrozenRoot(source);
        if (frozen && entries.TryGetValue(source, out var previous) && previous.ModifierTime == modifierTime)
            return previous.Record;
        var fields = new Dictionary<string, EvidenceValue>(source.Fields, StringComparer.Ordinal)
            { ["dynamic_bb_events"] = EmptyEvents };
        if (modifierTime is { } stamp) fields["packet_modifier_last_seen_ts_ms"] = new EvidenceInteger(stamp);
        var record = new EvidenceObject(fields) { SourcePairs = source.SourcePairs };
        var prepared = (EvidenceObject)(frozen ? FrozenEvidence.TakeOwnership(record) : FrozenEvidence.Capture(record));
        // Only protected inputs can use identity. Mutable public inputs always take a fresh snapshot.
        if (frozen) { entries.Remove(source); entries.Add(source, new(modifierTime, prepared)); }
        return prepared;
    }
}
