namespace EndfieldLogs.Runtime.Vision;

internal readonly record struct DialReading(double Fraction, bool Ready, string Element);

// A complete ring and the alternate ready artwork are confirmed across frames by ChargeTrack.
internal static class UltimateDial
{
    private const int N = PolarSamples.Count;

    private static bool HasButton(HudSpace view, int slot)
    {
        // The four action keys move into the centre of the diamond while LB is held.
        double x = view.Right - 422 + (slot == 0 ? -75 : slot == 2 ? 74 : 0);
        double y = 1776 + (slot == 1 ? -74 : slot == 3 ? 75 : 0);
        int edges = 0;
        for (int i = 0; i < N; i += 4)
        {
            var (dx, dy) = PolarSamples.Directions[i];
            if (view.At(x + dx * 29, y + dy * 29).Light - view.At(x + dx * 23, y + dy * 23).Light > 48) edges++;
        }
        return edges >= 12;
    }

    public static DialReading? Read(HudSpace view, HudLayout mode, int slot)
    {
        var (x, y) = view.Dial(mode, slot);
        if (mode == HudLayout.Expanded && !HasButton(view, slot)) return null;
        var expanded = mode == HudLayout.Expanded;
        var pad = mode == HudLayout.Gamepad;
        var radius = expanded ? 44 : pad ? 16 : 21;
        var outline = expanded ? 67 : pad ? 28 : 34;
        var readyBand = expanded ? 51 : pad ? 32 : 41;
        Span<bool> arc = stackalloc bool[N];
        Span<HudColor> tail = stackalloc HudColor[N / 4];
        int rim = 0, lit = 0, ink = 0, core = 0, line = 0, strong = 0;
        int clean = 0, prominent = 0, ivory = 0, silver = 0;
        int r = 0, g = 0, b = 0, count = 0;
        var center = view.At(x, y);
        for (int i = 0; i < N; i++)
        {
            var (dx, dy) = PolarSamples.Directions[i];
            HudColor Sample(double d) => view.At(x + dx * d, y + dy * d);
            var track = Sample(radius);
            var inner = Sample(radius - (expanded ? 10 : 8));
            var edge = Sample(outline);
            var border = Sample(readyBand);
            var symbol = Sample(pad ? 12 : 17);
            if (edge.Light - Sample(outline - 6).Light > 24 && edge.Light - Sample(outline + 6).Light > 16) rim++;
            if (edge.Light > 116 && edge.Light - Sample(outline - 7).Light > 20) line++;
            if (track.Distance(new(218, 211, 204)) < 20 && inner.Distance(track) > 28) ivory++;
            if (symbol.White) ink++;
            if (symbol.Min >= 222) prominent++;
            if (inner.Distance(center) <= 24) clean++;
            if (symbol.Light < 170 || symbol.Chroma > 45) core++;
            if (pad)
            {
                // The charged pad icon has a silver bezel. A bright attack effect can tint an empty disc.
                if (edge.Min >= 80 && edge.Chroma < 76) silver++;
                if (symbol.Distance(center) < 33 && (symbol.Chroma > 70 || symbol.Min > 148)) lit++;
                if (Math.Max(border.Light, Sample(33).Light) >= 102 && border.Light > Sample(24).Light + 7) strong++;
            }
            else
            {
                if ((border.Chroma >= 52 && border.Max >= 116 || border.Min >= 138 && border.Chroma < 65)
                    && border.Distance(Sample(readyBand - 8)) > 36) lit++;
                if (border.Distance(Sample(readyBand + 7)) > 42) strong++;
            }
            bool Filled(HudColor pixel) =>
                pixel.Chroma >= (pad ? 30 : 42) && pixel.Max >= 68 && pixel.Chroma > inner.Chroma + 17 ||
                pixel.Chroma < 54 && pixel.Min > 119 && pixel.Light > inner.Light + 26;
            var on = Filled(track);
            if (!on && pad && view.Scale < .8)
            {
                // At 1080p one sampled pixel can straddle the bezel. Check the inner lip too.
                var lip = Sample(radius - 2);
                if (Filled(lip)) { track = lip; on = true; }
            }
            arc[i] = on;
            if (i >= N - tail.Length) tail[i - (N - tail.Length)] = track;
            if (on)
            {
                r += track.R; g += track.G; b += track.B; count++;
            }
            if (expanded && track.Distance(Sample(53)) > 33 && track.Max > 105) line++;
        }
        var ready = pad ? lit >= N * .74 && strong > N * .28 && silver >= N * .52 :
            lit >= N * .64 && (strong >= N * .42 || prominent >= 12) && ink >= 5 && core >= 3 && clean < N * .86;
        if (ready) return new(1, true, pad ? center.Element : view.At(x, y + readyBand).Element);
        if (expanded)
        {
            if (ink < 2 && core < N * .8 || line < 8) return null;
        }
        else if (rim < N * .35 && line < N * .55 && !(clean > N * .65 && count > 9 && (line >= 12 || rim >= 10) && !pad) && ivory < N * .64) return null;
        if (PolarSamples.Fill(arc) is not { } fraction) return null;
        HudColor tint = count > 0 ? new(r / count, g / count, b / count) : default;
        // Bright effects behind the transparent, unfilled tail can close a ring for
        // several frames. The end of a real arc has the same tint as the rest.
        if (fraction > .75)
        {
            var changed = false;
            for (int i = 0; i < tail.Length; i++)
            {
                int index = N - tail.Length + i;
                if (!arc[index] || tail[i].Distance(tint) < 85) continue;
                arc[index] = false;
                changed = true;
            }
            if (changed)
            {
                if (PolarSamples.Fill(arc) is not { } corrected) return null;
                fraction = corrected;
            }
        }
        // Cut-ins can darken the ready symbol until its white pixels vanish. The wider
        // coloured bezel still surrounds the icon, so the inner disc is not an empty gauge.
        if (!pad && fraction < .7 && lit >= N * .55 && strong >= N * .7) return null;
        return new(fraction, false, count > 0 ? tint.Element : "");
    }
}
