namespace EndfieldLogs.Core.Resources;

// Only for confirmed grants of interchangeable layers. Each slot in a batch
// carries the entire batch's source mix, so trimming part of it preserves ratios.
internal static class LayerHistory
{
    // A confirmed renewal can displace the oldest equivalent layers.
    internal static void Refresh<T>(List<T> layers, int capacity, T source, int count = 1)
    {
        count = Math.Min(count, capacity);
        var excess = layers.Count + count - capacity;
        if (excess > 0) layers.RemoveRange(0, excess);
        Fill(layers, capacity, source, count);
    }

    // Permanent stock retains every prior grant. Clip only the incoming batch.
    internal static void Fill<T>(List<T> layers, int capacity, T source, int count = 1)
    {
        var accepted = Math.Min(count, capacity - layers.Count);
        for (var i = 0; i < accepted; i++) layers.Add(source);
    }
}
