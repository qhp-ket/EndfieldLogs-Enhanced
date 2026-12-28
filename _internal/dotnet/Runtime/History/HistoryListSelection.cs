namespace EndfieldLogs.Runtime.History;

/// <summary>Owner-thread index. Preserve selection order and keep the current record last.</summary>
internal sealed class HistoryListSelection
{
    private readonly Dictionary<string, HistoryRecord> index = new(StringComparer.Ordinal);
    private List<string> keys = [];
    internal IReadOnlyList<HistoryRecord> Records { get; private set; } = [];
    internal IReadOnlyList<HistoryRecord> Rows { get; private set; } = [];
    internal HistoryRecord? Find(string key) => index.GetValueOrDefault(key);

    internal void Refresh(IReadOnlyList<HistoryRecord> records)
    {
        Records = records;
        index.Clear();
        foreach (var row in records) index.TryAdd(row.Key, row);
        keys.RemoveAll(key => !index.ContainsKey(key));
        Resolve();
    }

    internal void Relocate(string path, string destination) =>
        keys = keys.Select(key => HistoryFiles.RelocateKey(key, path, destination)).ToList();

    internal bool Select(IEnumerable<string> requested, string? current)
    {
        var incoming = requested.Where(index.ContainsKey).ToArray();
        var remaining = incoming.ToHashSet(StringComparer.Ordinal);
        var order = keys.Where(remaining.Remove).ToList();
        order.AddRange(incoming.Where(remaining.Remove));
        if (current is not null && order.Remove(current)) order.Add(current);
        if (keys.SequenceEqual(order)) return false;
        keys = order;
        Resolve();
        return true;
    }

    private void Resolve() => Rows = Array.AsReadOnly(keys.Select(key => index[key]).ToArray());
}
