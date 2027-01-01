using System.Collections;

namespace EndfieldLogs.Core.Resources;

// Battle-local immutable entries, single producer. A snapshot pins its length and
// backing array. Growth never writes into an existing prefix or retains old arrays.
internal sealed class AppendBuffer<T>
{
    private T[] buffer = [];
    private readonly object identity = new();
    internal int Count { get; private set; }
    internal T this[int index] => buffer[index];

    internal void Add(T value)
    {
        if (Count == buffer.Length) Array.Resize(ref buffer, Math.Max(16, checked(Count * 2)));
        buffer[Count++] = value;
    }

    internal IReadOnlyList<T> Snapshot() => new Slice(buffer, Count, identity);
    internal static bool Continues(IReadOnlyList<T> before, IReadOnlyList<T> next) =>
        before is Slice a && next is Slice b && a.Identity == b.Identity && a.Count <= b.Count;

    private sealed class Slice(T[] values, int count, object identity) : IReadOnlyList<T>
    {
        internal object Identity => identity;
        public int Count => count;
        public T this[int index] => (uint)index < (uint)count ? values[index] : throw new ArgumentOutOfRangeException(nameof(index));
        public IEnumerator<T> GetEnumerator()
        {
            for (var i = 0; i < count; i++) yield return values[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
