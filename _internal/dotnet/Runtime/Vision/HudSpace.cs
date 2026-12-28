namespace EndfieldLogs.Runtime.Vision;

// 2160p reference coordinates. Anchor each cluster to its own edge on wide monitors.
internal readonly record struct HudColor(int R, int G, int B)
{
    public int Light => (R + G + B) / 3;
    public int Max => Math.Max(R, Math.Max(G, B));
    public int Min => Math.Min(R, Math.Min(G, B));
    public int Chroma => Max - Min;
    public int Distance(HudColor other) => Math.Max(Math.Abs(R - other.R), Math.Max(Math.Abs(G - other.G), Math.Abs(B - other.B)));
    public bool White => Min >= 175 && Chroma <= 60;
    public string Element => Chroma < 42 ? "Physical" : R > G && R > B ?
        (G > R * .57 ? "Pulse" : "Fire") : B > R ? "Cryst" : "Natural";
}

internal readonly struct HudSpace(VisionPixels pixels, PixelArea area, double scale)
{
    public readonly double Scale = scale;
    public double Center => area.Width / (2 * Scale);
    public double Right => area.Width / Scale;
    public HudColor At(double x, double y)
    {
        int u = (int)(x * Scale), v = (int)(area.Height + (y - 2160) * Scale);
        if ((uint)u >= (uint)area.Width || (uint)v >= (uint)area.Height) return default;
        u += area.X; v += area.Y;
        return new(pixels.At(u, v, 2), pixels.At(u, v, 1), pixels.At(u, v, 0));
    }
    public HudColor Mean(double x, double y, double half)
    {
        int n = 0, r = 0, g = 0, b = 0;
        var step = 1 / Scale;
        for (var dy = -half; dy <= half; dy += step)
            for (var dx = -half; dx <= half; dx += step)
            {
                var c = At(x + dx, y + dy);
                r += c.R; g += c.G; b += c.B; n++;
            }
        return new(r / n, g / n, b / n);
    }
}

internal enum HudLayout { Keyboard, Gamepad, Expanded }
internal static class HudAnchors
{
    public static (double X, double Y) Dial(this HudSpace view, HudLayout mode, int slot) => mode switch
    {
        HudLayout.Keyboard => (view.Right - 685 + 192 * slot, 1783),
        HudLayout.Gamepad => Diamond(view.Right - 286, 1850, 211, 204, slot),
        _ => Diamond(view.Right - 422, 1776, 282, 282, slot),
    };
    public static (double X, double Y) Button(this HudSpace view, HudLayout mode, int slot) => mode switch
    {
        HudLayout.Keyboard => (view.Right - 685 + 192 * slot, 1934),
        HudLayout.Gamepad => Diamond(view.Right - 286, 1850, 127, 118, slot),
        _ => Diamond(view.Right - 422, 1776, 151, 151, slot),
    };
    private static (double X, double Y) Diamond(double x, double y, double dx, double dy, int slot) =>
        slot switch { 0 => (x - dx, y), 1 => (x, y - dy), 2 => (x + dx, y), _ => (x, y + dx) };
}

internal static class PolarSamples
{
    public const int Count = 96;
    public static readonly (double X, double Y)[] Directions = Enumerable.Range(0, Count).Select(i =>
        (Math.Sin(i * Math.Tau / Count), -Math.Cos(i * Math.Tau / Count))).ToArray();

    // Best single clockwise interval anchored at 12 o'clock. Reject scattered highlights.
    public static double? Fill(ReadOnlySpan<bool> arc)
    {
        int total = 0, score = 0, best = 0, end = 0;
        for (int i = 0; i < arc.Length; i++)
        {
            if (arc[i]) total++;
            score += arc[i] ? 1 : -1;
            if (score > best) { best = score; end = i + 1; }
        }
        return total - best > arc.Length * .155 ? null : end / (double)arc.Length;
    }
}
