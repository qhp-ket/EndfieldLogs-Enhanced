namespace EndfieldLogs.Runtime.Vision;

// Presets have two additional anchors that a freehand rectangle does not: the fixed-width CD rail
// above the HP bar and the crossed ring that replaces a defeated operator's portrait.
internal static class ComboRail
{
    internal static void Refine(VisionPixels pixels, PixelArea area, VisionLayoutCandidate candidate, VisionObservation[] slots)
    {
        if (candidate.ReferenceScale < .3) return; // Keep custom and stretched regions on their own pixel evidence.
        var view = new HudSpace(pixels, area, candidate.ReferenceScale);
        var layout = candidate.Name switch
        {
            "gamepad" => HudLayout.Gamepad, "gamepad_expanded" => HudLayout.Expanded, _ => HudLayout.Keyboard,
        };
        var pad = layout != HudLayout.Keyboard;
        var strong = 0;
        var unanchored = 0;
        for (var i = 0; i < slots.Length; ++i)
        {
            var (x, y) = SquadPanel.Portrait(layout, i);
            var cy = y + (pad && i < 3 ? 1.5 : 0);
            var hp = SquadMarks.Health(view.At(x - 79, cy + 13)) || SquadMarks.Health(view.At(x - 82, cy + 13));
            if (hp && Measure(view, x, cy, pad) is { } rail)
            {
                slots[i] = rail with { FixedRail = true };
                ++strong;
            }
            else if (Defeated(view, x, y - (pad && i < 3 ? 68 : 72)))
            {
                slots[i] = new(true, Dead: true, Confidence: 1, Reason: "defeat_ring");
                ++strong;
            }
            else if (pad && !hp && EmptyCircle(view, x, y - (i == 3 ? 61 : 60)))
                slots[i] = new(true, Empty: true, Confidence: .75, Reason: "empty_circle");
            else if (!hp && slots[i].Consumed) unanchored++;
        }
        // On a covered or missing panel, nearly every generic crop can look like an empty bar.
        // One consumed slot alongside other readable evidence is a normal observation.
        if (strong == 0 && unanchored >= 3) Array.Fill(slots, new(Reason: "obscured_rail"));
        if (pad || strong is not (1 or 2 or 3)) return;
        var panel = SquadPanel.Read(view, layout);
        var count = 4 - SquadMarks.KeyboardOffset(view, panel.Active);
        if (count != strong) return;
        for (var i = count; i < 4; i++)
            slots[i] = new(true, Empty: true, Confidence: .75, Reason: "short_party");
    }

    private static VisionObservation? Measure(HudSpace view, double x, double y, bool pad)
    {
        if (!pad && !SquadMarks.HasTicks(view, x, y)) return null;
        // An in-progress rail is grey, even at 99%. Confirm ready only from the white finish.
        const int width = 82;
        int white = 0, end = 0, total = 0, dark = 0;
        for (int j = 0; j < width; j++)
        {
            var sample = view.At(x - 81 + 2 * j, y);
            if (sample.Light >= 117 && sample.Chroma < 57)
            {
                if (sample.Min >= 199) white++;
                if (end + 1 >= j) end = j + 1;
                total++;
            }
            else if (sample.Light < 98) dark++;
        }
        if (end >= width - 1 && white >= 73) return new(true, 1, Ready: true, Confidence: 1, Reason: "white_rail");
        if (end < 2 || total - end > 2 || dark + total < width - 3 || white > 5) return null;
        return new(true, Math.Min(end / (double)width, .99), Partial: true, Confidence: 1, Reason: "grey_rail");
    }

    private static bool EmptyCircle(HudSpace view, double x, double y)
    {
        int bright = 0;
        for (int i = 0; i < PolarSamples.Count; i += 4)
        {
            var (dx, dy) = PolarSamples.Directions[i];
            int Sample(int r) => view.At(x + r * dx, y + r * dy).Light;
            if (Math.Max(Sample(59), Sample(61)) > Math.Max(Sample(54), Sample(66)) + 11) bright++;
        }
        return bright >= 17;
    }

    private static bool Defeated(HudSpace view, double x, double y)
    {
        int rim = 0;
        for (int i = 0; i < PolarSamples.Count; i += 4)
        {
            var (dx, dy) = PolarSamples.Directions[i];
            var edge = view.At(x + 26.5 * dx, y + 26.5 * dy);
            if (edge.Light >= 110 && edge.Chroma < 48 && edge.Light - view.At(x + 18 * dx, y + 18 * dy).Light > 23) rim++;
        }
        if (rim < 17) return false;
        int slash = 0;
        for (int d = -12; d <= 12; d += 3)
        {
            var on = Math.Max(view.At(x + d, y + d - 2).Light, Math.Max(view.At(x + d, y + d).Light, view.At(x + d, y + d + 2).Light));
            if (on >= 97 && on > view.At(x + d, y + d + 7).Light + 24) slash++;
        }
        return slash >= 4;
    }
}
