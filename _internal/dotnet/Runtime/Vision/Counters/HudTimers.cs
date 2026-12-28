namespace EndfieldLogs.Runtime.Vision;

internal readonly record struct SkillTimer(bool Active, double? Fraction);
internal readonly record struct LastingUltimate(string Key, double Fraction);

internal static class HudTimers
{
    public static double? BaseDuration(string key) => key switch
    {
        "chr_0016_laevat" => 15, "chr_0030_zhuangfy" => 25, "chr_0017_yvonne" => 7, _ => null,
    };
    public static double? SkillDuration(string key) => key switch
    {
        "chr_0036_jsspsi" or "chr_0037_minghe" => 20, _ => null,
    };

    public static LastingUltimate? Ultimate(HudSpace view)
    {
        // A persistent bar may belong to an off-field operator. Never assign it to the leader by default.
        const int length = 158;
        string? key = null;
        int hits = 0, empty = 0, edge = 0, thin = 0, rail = 0;
        for (int i = 0; i < length; i++)
        {
            double x = view.Center - 314 + i * 4;
            var c = view.At(x, 1937.5);
            string? candidate = c switch
            {
                { R: > 120 } when c.R > c.G * 1.65 && c.G < c.B + 52 && c.R - c.B > 64 => "chr_0016_laevat",
                { R: > 120 } when c.G > c.R * .68 && c.G - c.B > 62 => "chr_0030_zhuangfy",
                { G: > 123 } when c.B > c.G * .72 && c.G - c.R > 50 => "chr_0017_yvonne",
                _ => null,
            };
            if (candidate is not null && (candidate == key || i <= 1 && key is null) && empty < 3)
            {
                key = candidate; hits++; edge = i + 1; empty = 0;
                if (view.At(x, 1931).Distance(c) > 60 && view.At(x, 1944).Distance(c) > 60) thin++;
            }
            else
            {
                empty++;
                if (c.Light < 110 && c.Chroma < 62) rail++;
            }
        }
        if (key is null || hits < 2 || thin < hits * .72 || hits + rail < length * .83) return null;
        return new(key, edge / (double)length);
    }

    public static SkillTimer? Skill(HudSpace view, HudLayout layout, int slot, string key)
    {
        if (SkillDuration(key) is null) return null;
        var (x, y) = view.Button(layout, slot);
        Span<bool> remaining = stackalloc bool[PolarSamples.Count];
        int ring = 0, disc = 0, ink = 0, gold = 0, normal = 0, track = 0;
        for (int i = 0; i < PolarSamples.Count; i++)
        {
            var (dx, dy) = PolarSamples.Directions[i];
            HudColor At(double r) => view.At(x + dx * r, y + dy * r);
            var inside = At(49);
            var arc = At(58);
            if (At(40).Light > inside.Light + 43) normal++;
            if (At(32).Light > At(37).Light + 38) ring++;
            if (At(31).Min > 149) ink++;
            if (At(69).Light > At(65).Light + 12) disc++;
            if (dy > .56 && inside.R - inside.B > 49 && inside.G - inside.B > 26) gold++;
            remaining[PolarSamples.Count - i - 1] = arc.Light > inside.Light + 18;
            if (arc.Light > 13 && arc.Distance(inside) < 28) track++;
        }
        bool si = key == "chr_0036_jsspsi";
        if (si && normal > 34) return new(false, null);
        if (si && (ring < 21 || ink < 21) || !si && gold < 4)
            return !si && disc > 32 && ink > 9 && track > 54 ? new(false, null) : null;
        if (disc < 18 && ink < 24) return null;
        // Cast two changes the symbol but keeps the same draining arc.
        return new(true, PolarSamples.Fill(remaining));
    }
}
