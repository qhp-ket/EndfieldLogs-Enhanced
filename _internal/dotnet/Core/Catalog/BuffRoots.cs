using System.Collections;
using System.Collections.Concurrent;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Catalog;

/// <summary>Validate once per definition. Analysis-only additions do not enumerate or modify official data.</summary>
internal sealed class BuffRoots : IReadOnlyDictionary<string, EvidenceObject>
{
    private readonly IEnumerable<string> keys;
    private readonly Func<string, EvidenceObject?> lookup;

    internal BuffRoots(IReadOnlyDictionary<string, EvidenceValue> entries, Func<string, EvidenceValue, EvidenceObject?> validate)
    {
        ConcurrentDictionary<string, EvidenceObject?> verified = new(StringComparer.Ordinal);
        Count = entries.Count;
        keys = entries.Keys;
        EvidenceObject? Read(string name) => validate(name, entries[name]);
        Func<string, EvidenceObject?> read = Read;
        lookup = key => verified.TryGetValue(key, out var root) ? root
            : entries.ContainsKey(key) ? verified.GetOrAdd(key, read) : null;
    }

    internal BuffRoots(IReadOnlyDictionary<string, EvidenceObject> roots, string extra, EvidenceObject projection)
    {
        Count = roots.Count + 1;
        keys = roots.Keys.Append(extra);
        lookup = key => key == extra ? projection : roots.GetValueOrDefault(key);
    }

    public int Count { get; }
    public IEnumerable<string> Keys => keys;
    public IEnumerable<EvidenceObject> Values => this.Select(pair => pair.Value);
    public EvidenceObject this[string key] => lookup(key) ?? throw new KeyNotFoundException(key);
    public bool ContainsKey(string key) => lookup(key) is not null;
    public bool TryGetValue(string key, out EvidenceObject value) => (value = lookup(key)!) is not null;
    public IEnumerator<KeyValuePair<string, EvidenceObject>> GetEnumerator()
    {
        foreach (var key in keys)
            if (lookup(key) is { } root) yield return new(key, root);
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
