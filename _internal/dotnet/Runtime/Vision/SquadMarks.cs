namespace EndfieldLogs.Runtime.Vision;

// Keyboard portraits are left-aligned, but the action buttons are right-aligned for a short party.
// A masked ultimate, a black portrait or an incomplete packet roster alone is not an empty place.
internal static class SquadMarks
{
    internal static bool HasTicks(HudSpace view, double x, double y)
    {
        bool Tick(double u)
        {
            var dim = Math.Min(view.At(u, y + 7).Light, view.At(u, y + 20).Light);
            for (int dy = 11; dy <= 16; ++dy)
            {
                var pixel = view.At(u, y + dy);
                if (pixel.Light >= 121 && pixel.Chroma <= 61 && pixel.Light - dim >= 43) return true;
            }
            return false;
        }
        return Tick(x - 94) && Tick(x + 94);
    }

    internal static bool Health(HudColor c) =>
        c.B > 133 && c.G > 129 && c.G - c.R > 57 && c.B - c.R > 58 ||
        c.R > 145 && c.R - c.G > 48 && c.B > 75 && c.R - c.B > 28;

    internal static int KeyboardOffset(HudSpace view, int? active)
    {
        if (!active.HasValue || active == 3) return 0;
        int occupied = 0;
        for (int slot = 0; slot < 4; slot++)
        {
            var (x, y) = SquadPanel.Portrait(HudLayout.Keyboard, slot);
            if (HasTicks(view, x, y))
            {
                if (slot != occupied) return 0;
                occupied++;
            }
            else if (Health(view.At(x - 75, y + 14)) || Health(view.At(x - 25, y + 14))) return 0;
        }
        if (occupied <= active || occupied == 4) return 0;
        // An attack can dim several portraits together. Confirm the short row on the opposite side too.
        int offset = 4 - occupied;
        for (int slot = 0; slot <= offset; slot++)
            if (ActionButton(view, slot) != (slot == offset)) return 0;
        return offset;
    }

    private static bool ActionButton(HudSpace view, int slot)
    {
        var (x, y) = view.Button(HudLayout.Keyboard, slot);
        int edge = 0;
        for (var i = 0; i < PolarSamples.Count; i += 4)
        {
            var (dx, dy) = PolarSamples.Directions[i];
            int Sample(int r) => view.At(x + r * dx, y + r * dy).Light;
            var rim = Sample(69);
            if (Math.Abs(rim - Sample(65)) > 30 || Math.Abs(rim - Sample(61)) > 48 || Math.Abs(rim - Sample(76)) > 55) edge++;
        }
        return edge >= 15;
    }
}
