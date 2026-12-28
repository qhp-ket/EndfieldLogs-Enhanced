namespace EndfieldLogs.Runtime.Vision;

internal sealed record HudFrame(HudSpace View, SquadPanel Panel, DialReading?[] Dials)
{
    public int ButtonOffset { get; private init; }
    private static readonly HudLayout[] Layouts = Enum.GetValues<HudLayout>();

    // Use the same game area and pixel buffer for every reader. An explicit combo calibration only
    // describes its own strips, so the other readers still need their standard HUD anchors.
    public static HudFrame? Locate(VisionPixels pixels, PixelArea area, string layout, bool ultimates)
    {
        if (area.Width < 480 || area.Height < 270) return null;
        HudFrame? best = null;
        int bestScore = 0;
        double height = area.Height / 2160d, fit = Math.Min(height, area.Width / 3840d);
        for (int variant = 0; variant < 2; variant++)
        {
            if (variant > 0 && Math.Abs(height - fit) < .005) break;
            HudSpace view = new(pixels, area, variant == 0 ? fit : height);
            foreach (var mode in Layouts)
            {
                if (layout == "keyboard" && mode != HudLayout.Keyboard ||
                    layout is "gamepad" or "gamepad_expanded" && mode == HudLayout.Keyboard) continue;
                var panel = SquadPanel.Read(view, mode);
                int score = panel.Rails + (panel.Active.HasValue ? 6 : 0) + (panel.InCombat ? 1 : 0);
                DialReading?[] dials = ultimates ? new DialReading?[4] : [];
                int recognized = 0;
                if (ultimates)
                {
                    for (int slot = 0; slot < 4; slot++)
                        if ((dials[slot] = UltimateDial.Read(view, mode, slot)) is not null) recognized++;
                    // A small isolated highlight in the scene isn't sufficient evidence of a panel.
                    if (recognized < 2 && !panel.InCombat && !panel.Active.HasValue) continue;
                    score += recognized * 4;
                }
                // A single bar during a cutscene can otherwise switch the layout and lose held values.
                if (!panel.Active.HasValue && recognized == 0 && (!panel.InCombat || panel.Rails < 2)) continue;
                if (score <= bestScore) continue;
                var offset = mode == HudLayout.Keyboard ? SquadMarks.KeyboardOffset(view, panel.Active) : 0;
                if (ultimates && offset > 0)
                {
                    var first = Array.FindIndex(dials, d => d.HasValue);
                    if (first >= 0 && first < offset) offset = 0;
                    else
                    {
                        Array.Copy(dials, offset, dials, 0, 4 - offset);
                        Array.Clear(dials, 4 - offset, offset);
                    }
                }
                bestScore = score; best = new(view, panel, dials) { ButtonOffset = offset };
                if (score >= (ultimates ? 26 : 10)) return best;
            }
        }
        return best;
    }

    public string Layout => Panel.Layout switch
    {
        HudLayout.Gamepad => "gamepad", HudLayout.Expanded => "gamepad_expanded", _ => "keyboard",
    };
}
