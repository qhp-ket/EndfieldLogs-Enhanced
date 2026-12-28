namespace EndfieldLogs.Runtime.Vision;

internal readonly record struct SquadPanel(HudLayout Layout, int? Active, int Rails, bool InCombat)
{
    internal static (double X, double Y) Portrait(HudLayout layout, int slot)
    {
        if (layout == HudLayout.Keyboard) return (168.5 + slot * 233.7, 1979);
        int d = layout == HudLayout.Expanded ? 16 : 0;
        return slot switch
        {
            0 => (302 - d, 1909), 1 => (464, 1733 - d), 2 => (625 + d, 1909), _ => (464, 2071 + d),
        };
    }

    // Require both the small diamond and the chevron. A leader flag from the bag isn't a control observation.
    private static int Marker(HudSpace view, double x, double y, double scale)
    {
        var score = 0;
        // The icon has a dark outline even over white scenery. Test contrast within the chevron,
        // so a bright cutscene cannot turn every portrait into a leader.
        HudColor Sample(double dx, double dy) => view.At(x + dx * scale, y + dy * scale);
        var notch = Sample(0, 0).Light;
        if (Sample(0, -8) is { White: true } diamond && diamond.Light > notch + 32 &&
            Sample(0, 7) is { White: true } center && center.Light > notch + 32 &&
            Sample(-11, 0).White && Sample(11, 0).White &&
            Sample(-11, 0).Light > Sample(-9, 7).Light + 25 && Sample(11, 0).Light > Sample(9, 7).Light + 25)
            return 11;
        bool White(double dx, double dy) => view.At(x + dx * scale, y + dy * scale).White;
        if (White(0, -9)) score += 2;
        if (White(0, 8)) score += 2;
        if (White(0, 0)) score -= 2;
        for (int side = -1; side <= 1; side += 2)
        {
            if (White(13 * side, -2)) score++;
            if (White(9 * side, 2)) score++;
            if (White(5 * side, 6)) score++;
            if (White(10 * side, -10)) score--;
            if (White(18 * side, 5)) score--;
        }
        return score;
    }

    public static SquadPanel Read(HudSpace view, HudLayout layout)
    {
        int? active = null;
        var keyboard = layout == HudLayout.Keyboard;
        int best = 6, rails = 0, combat = 0;
        for (int slot = 0; slot < 4; slot++)
        {
            var (x, y) = Portrait(layout, slot);
            int score = 0;
            var markerX = keyboard ? x : x - 2.5;
            for (int dy = -2; dy <= 2; dy += 2)
                score = Math.Max(score, Marker(view, markerX, y - (keyboard ? 165 : 146) + dy, keyboard ? 1 : .87));
            if (score > best) { active = slot; best = score; }
            else if (score == best) active = null;
            int hp = 0, energy = 0;
            for (int dx = -76; dx < 78; dx += 8)
            {
                var strip = view.At(x + dx, y + 15);
                if (strip.Chroma > 55 && strip.Max > 105 && strip.Min < 155) hp++;
                var cd = view.At(x + dx, y);
                if (cd.Chroma < 35 && cd.Light > 125 && Math.Abs(cd.Light - view.At(x + dx, y - 2).Light) < 21) energy++;
            }
            if (hp >= 2) rails++;
            if (hp >= 2 && energy >= 14) combat++;
        }
        return new(layout, active, rails, combat > 0);
    }
}
