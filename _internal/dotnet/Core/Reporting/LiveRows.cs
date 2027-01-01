using System.Collections;

namespace EndfieldLogs.Core.Reporting;

/// <summary>Immutable summary snapshot. A consumer can skip rows only if it saw
/// this exact predecessor. Tokens never retain the previous snapshot.</summary>
internal sealed class LiveRows<T>(T[] rows, object? predecessor, int appendedAt, int[] changed) : IReadOnlyList<T>
{
    internal object Token { get; } = new();
    internal bool Follows(object? token) => token != null && ReferenceEquals(predecessor, token);
    internal IReadOnlyList<int> Changed => changed;
    internal int AppendedAt => appendedAt;
    internal int StablePrefix => changed.Length == 0 ? appendedAt : Math.Min(appendedAt, changed.Min());
    internal IEnumerable<int> Updates()
    {
        foreach (var index in changed) yield return index;
        for (var index = appendedAt; index < rows.Length; index++) yield return index;
    }
    public int Count => rows.Length;
    public T this[int index] => rows[index];
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)rows).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => rows.GetEnumerator();
}
