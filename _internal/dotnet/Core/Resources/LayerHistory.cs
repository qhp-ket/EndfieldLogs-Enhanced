namespace EndfieldLogs.Core.Resources;

// Only for confirmed grants of interchangeable layers. Each slot in a batch
// carries the entire batch's source mix, so trimming part of it preserves ratios.
internal static class LayerHistory
{
    internal static void Grant<T>(List<T> layers, int capacity, T source, int count = 1)
    {
        count = Math.Min(count, capacity);
        var excess = layers.Count + count - capacity;
        if (excess > 0) layers.RemoveRange(0, excess);
        for (var i = 0; i < count; i++) layers.Add(source);
    }
}
