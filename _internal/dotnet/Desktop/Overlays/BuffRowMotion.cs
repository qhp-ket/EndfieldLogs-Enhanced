using System.Diagnostics;

namespace EndfieldLogs.Desktop.Overlays;

// Offsets are fractions of a row, so the same transition works at every scale.
// A slide only requests frames while active. Normal countdown ticks keep the
// original start time and never re-arm an animation.
internal readonly record struct BuffSlide(double Distance, long Start)
{
    private const double DurationMs = 180;
    internal double Offset(long now)
    {
        if (Distance == 0) return 0;
        var remaining = Math.Clamp(1 - Stopwatch.GetElapsedTime(Start, now).TotalMilliseconds / DurationMs, 0, 1);
        return Distance * remaining * remaining;
    }
}

internal sealed record BuffRow(string Name, string Source, string Target, string Code, double Remaining, double Duration,
    int Layer = 0, int LayerCount = 0, int Stacks = 0, int Capacity = 0)
{
    internal bool Counting => Capacity > 0 && Remaining <= 0;
    internal double Progress => Math.Clamp(Counting ? (double)Stacks / Capacity : Duration > 0 ? Remaining / Duration : 0, 0, 1);
    internal string Suffix { get; } = LayerCount > 0 ? $"·共{LayerCount}层" : Layer > 0 ? $"·第{Layer}层" : "";
    internal string DisplayName => Capacity > 0 && !Counting ? Name + "·满层" : Name + Suffix;
    internal BuffSlide Slide { get; set; }

    internal static void Arrange(BuffRow[] previous, BuffRow[] current, long now)
    {
        // A grouped effect has no stable instance id in the display snapshot. Match
        // the current expiry rank within each effect, not a permanent layer identity.
        Span<bool> used = stackalloc bool[previous.Length];
        used.Clear();
        for (var i = 0; i < current.Length; i++)
        {
            var item = current[i];
            item.Slide = new(.38, now);
            for (var j = 0; j < previous.Length; j++)
            {
                var old = previous[j];
                if (used[j] || item.Code != old.Code || item.Source != old.Source ||
                    item.Target != old.Target || item.Name != old.Name || item.Layer != old.Layer) continue;
                used[j] = true;
                if (i != j) item.Slide = new(Math.Clamp(j - i + old.Slide.Offset(now), -.42, .42), now);
                else if (item.Remaining > old.Remaining + .15) item.Slide = new(-.2, now);
                else item.Slide = old.Slide;
                break;
            }
        }
    }
}
