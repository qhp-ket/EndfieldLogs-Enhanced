namespace EndfieldLogs.Runtime.Vision;

internal readonly record struct CounterValue(string Id, string Name, int? Value, int? Cap);

// Relative to the centre of the large badge. Small counters use the same geometry on each portrait.
internal readonly struct ResourceIcons
{
    private readonly HudSpace view;
    private readonly double X, Y, Scale;
    internal ResourceIcons(HudSpace view, int? portrait)
    {
        this.view = view;
        if (portrait is int slot)
        {
            X = 97.5 + slot * 233.7; Y = 1943; Scale = .7;
            return;
        }
        // HP animates relative to the skill point rail. Align using its cap and coloured interior.
        Scale = 1;
        int best = -1;
        ReadOnlySpan<(int X, double Y)> offsets = [(-384, 1983.5), (-367, 1969.5), (-404, 1992.5)];
        foreach (var (dx, y) in offsets)
        {
            var x = view.Center + dx;
            int score = view.At(x + 53, y + 12).White ? 2 : 0;
            for (int i = 0; i < 3; i++)
                if (view.At(x + 71 + i * 8, y + 12) is { B: > 152, G: > 130, R: < 97 }) score++;
            if (score > best) { best = score; X = x; Y = y; }
        }
    }
    private HudColor Sample(double x, double y, double radius = 2) =>
        view.Mean(X + x * Scale, Y + y * Scale, Math.Min(3, radius * Scale));

    // Solid flashes, dimmers and flat HUD backgrounds are not valid counters, even when their
    // colors happen to match all the lit (or all the empty) segments.
    private bool HasDetail()
    {
        var center = Sample(0, 0, 1);
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (x == 0 && y == 0) continue;
                int offset = x == 0 || y == 0 ? 24 : 18;
                if (center.Distance(Sample(x * offset, y * offset, 1)) > 12) return true;
            }
        return false;
    }

    public static bool Supported(string key) => key is "chr_0016_laevat" or "chr_0034_typhoea" or
        "chr_0030_zhuangfy" or "chr_0036_jsspsi" or "chr_0040_sweetpie";

    public void Read(string key, bool visible, List<CounterValue> values)
    {
        visible = visible && HasDetail();
        switch (key)
        {
            case "chr_0016_laevat":
                values.Add(new("flame", "熔火", visible ? Flame() : null, 4));
                break;
            case "chr_0034_typhoea":
                values.Add(new("arrow", "猎矢", visible ? Arrows() : null, 4));
                values.Add(new("sign", "启示", visible ? Signs() : null, 8));
                break;
            case "chr_0030_zhuangfy":
                values.Add(new("sword", "青霆剑", visible ? Swords() : null, 9));
                break;
            case "chr_0040_sweetpie":
                var (blades, corners) = visible ? Weapons() : (null, null);
                values.Add(new("weapons", "武器", blades, 3));
                values.Add(new("heat", "热切", corners, 3));
                break;
            case "chr_0036_jsspsi":
                values.Add(new("stacks", "伤害层数", visible ? StackBadge.Read(view, X, Y, Scale) : null, null));
                break;
        }
    }

    private int? Flame()
    {
        ReadOnlySpan<(int X, int Y)> petals = [(18,-18), (18,18), (-18,18), (-18,-18)];
        int white = 0, red = 0;
        foreach (var (dx, dy) in petals)
        {
            var c = Sample(dx, dy, 3);
            if (c.R >= 151 && c.R - c.G > 64 && c.R > c.B + 47) red++;
            else if (c.Min > 130 && c.Chroma < 69) white++;
            else if (c.Max > 126 || c.Chroma > 47) return null;
        }
        if (red == 4) return 4;
        if (red > 0 || white == 4) return null;
        // At small sizes the separator is only one pixel across. Read its centre, not the edge.
        var gap = Scale * view.Scale < .5 ? 0 : 2;
        if (white == 0 && (Sample(0, -13, gap).Light >= 77 || Sample(-17, 0, gap).Light >= 78 ||
            Sample(0, 13, gap).Light >= 76 || Sample(-18, -18).Light < 29 ||
            Sample(0, -13, gap).Light >= Sample(-18, -18).Light - 5)) return null;
        return white;
    }

    private int? Arrows()
    {
        int count = 0, dark = 0;
        for (int i = 0; i < 4; i++)
        {
            var y = 20 - 14.5 * i;
            var c = Sample(-21, y, 2.7);
            var tail = Sample(-32, y);
            if (c.G >= 157 && c.B > 119 && (c.G - c.R > 38 || tail.G > 174 && tail.B > 122))
            {
                if (i != count) return null;
                count++;
            }
            else if (c.Max > 150 || c.Chroma > 62) return null;
            else if (c.Light is >= 45 and <= 140 && Sample(-21, y + 7, 1).Light < c.Light - 7) dark++;
        }
        return count == 0 && dark < 2 ? null : count;
    }

    private int? Signs()
    {
        int count = 0, dark = 0;
        for (int i = 0; i < 8; i++)
        {
            var x = 16.5 + 14.5 * (i % 2);
            var y = 20 - 14.5 * (i / 2);
            var c = Sample(x, y, 2);
            if (c.Min >= 177 && c.Chroma < 58)
            {
                if (count != i) return null;
                count++;
            }
            else if (c.Max > 188 || c.Chroma > 60) return null;
            else if (c.Light > 48 && c.Light > Sample(x, y + 7, .7).Light + 14) dark++;
        }
        return count == 0 && dark < 3 ? null : count;
    }

    private int? Swords()
    {
        int lit = 0, dark = 0;
        for (int row = -1; row <= 1; row++)
            for (int column = -1; column <= 1; column++)
            {
                var x = -12 + (row + column) * 13.25;
                var y = -7 + (row - column) * 13.25;
                var c = Sample(x, y);
                if (c.G > 156 && c.B > 131 && c.G - c.R >= 31) lit++;
                else if (c.Light is >= 42 and < 130 && c.Chroma < 62 && Sample(x + 8, y, 1).Light < c.Light - 11) dark++;
                else if (c.Light > 150) return null;
            }
        return lit + dark < 6 ? null : lit;
    }

    private (int? Blades, int? Corners) Weapons()
    {
        ReadOnlySpan<(int X, int Y)> points = [(-5,-22), (9,5), (-14,-3), (-23,-29), (25,-10), (-7,27)];
        int blades = 0, corners = 0;
        for (int i = 0; i < points.Length; i++)
        {
            var c = Sample(points[i].X, points[i].Y, 2);
            if (c.Max < 103 && c.Chroma < 50) continue;
            if (i < 3 && i == blades && c.R >= 150 && c.G > 95 && c.G - c.B >= 43 && c.R - c.B > 82) blades++;
            else if (i >= 3 && i == 3 + corners && c.R >= 121 && c.R - c.B >= 62 &&
                (c.R - c.G >= 62 || c.R > 220 && c.R - c.G >= 50 && c.R - c.B >= 90)) corners++;
            else return (null, null);
        }
        if (blades + corners == 0)
        {
            // An empty weapon badge still has dark dividers. A concealed, flat panel does not.
            var middle = Sample(-6, -5).Light;
            if (middle + 12 > Math.Max(Sample(-5, -22).Light, Sample(9, 5).Light)) return (null, null);
        }
        return (blades, corners);
    }
}
