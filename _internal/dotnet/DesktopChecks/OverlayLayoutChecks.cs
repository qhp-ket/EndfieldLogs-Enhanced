using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Desktop.Verification;

internal static class OverlayLayoutChecks
{
    private static EvidenceObject Damage(int total, double dps = 0, bool energy = true, int count = 4)
    {
        var rows = HudSamples.Squad.Take(count).Select((actor, i) => TraceData.Make(
            ("character_key", actor.CharacterKey), ("character_name", count == 1 ? "用于检查超长名称的干员" : actor.DisplayName),
            ("total_damage", i == 0 ? total : 0), ("total_rd", i == 0 ? total : 0),
            ("crit_rate", i == 0 ? 1d : .556),
            ("energy", energy ? TraceData.Make(("spent", 400), ("recovered", i * 170)) : null))).ToArray();
        return TraceData.Make(("type", "analysis_summary"), ("snapshot", TraceData.Make(
            ("battle", TraceData.Make(("total_damage", total), ("total_dps", dps), ("duration_ms", total == 0 ? 0 : 108000))),
            ("participants", rows), ("resource_participants", rows))));
    }

    internal static void Run(AvatarCache avatars, Action<string, bool> check, string preview)
    {
        check("damage_full_seven_digits", DamageNumbers.Amount(1_000_000) == "1,000,000" &&
            DamageNumbers.Amount(9_999_999) == "9,999,999" && DamageNumbers.Amount(null) == "—" &&
            DamageNumbers.Amount(-0d) == "0");
        check("damage_compact_thresholds", DamageNumbers.Amount(1_234_567.8, perSecond: true) == "1,234.57K" &&
            DamageNumbers.Amount(10_000_000) == "10.00M" && DamageNumbers.Amount(1_000_000_000) == "1.00B" &&
            DamageNumbers.Amount(-123_456_789_012).Length <= DamageNumbers.AmountSample.Length);
        check("damage_percent_one_decimal", DamageNumbers.Percent(1) == "100.0%" &&
            DamageNumbers.Percent(.07845) == "7.8%" && DamageNumbers.Percent(0) == "0.0%" &&
            DamageNumbers.Percent(.0001) == "<0.1%" && DamageNumbers.Percent(null) == "—");
        var frames = new[] { Damage(0, energy: false), Damage(999_999, 999_999), Damage(3_924_473, 36_075.5),
            Damage(9_999_999, 999_999.9), Damage(18_000_000, 180_000), Damage(888_888_888, 8_888_888.8),
            Damage(1_234_567_890, 1_234_567.8) };
        var defaults = SettingsCodec.DefaultOverlays();
        CheckPlacement(avatars, defaults, frames[3], check, preview);
        foreach (var item in defaults.Where(e => e.SourceValue == "damage"))
        foreach (var dpi in new[] { 1, 1.5, 1.75, 2 })
        {
            var skin = NativeSkins.Builtin("damage");
            var canvas = new OverlayCanvas(avatars).Apply(item, skin);
            canvas.SetDpi(dpi);
            var initialWidth = canvas.NaturalSize.Width;
            var sizes = frames.Select(frame => { canvas.Receive(frame); return canvas.NaturalSize; }).ToArray();
            var key = $"damage_{item.ResourceAttribution}_{dpi * 100}";
            check(key + "_stable_from_roster_through_combat", sizes.Distinct().Count() == 1 && initialWidth == sizes[0].Width);
            canvas.ArrangeSurface(canvas.NaturalSize);
            var hits = canvas.Arranged.Single().Layout.Hits;
            check(key + "_unabbreviated_hover", hits.Any(h => h.Text.Contains(1_234_567_890d.ToString("N2"))) &&
                hits.Any(h => h.Text.Contains("CRIT 100.0%")));
            canvas.Receive(Damage(1, count: 1));
            check(key + "_variable_height_and_full_name", canvas.NaturalSize.Width == initialWidth &&
                canvas.NaturalSize.Height < sizes[0].Height && canvas.Arranged.Single().Layout.Hits
                    .Any(hit => hit.Text.Contains("用于检查超长名称的干员")));
            canvas.Apply(item with { HideTitleBar = true }, skin);
            var compact = canvas.NaturalSize;
            canvas.Receive(frames[0]);
            check(key + "_titleless_keeps_width", compact.Width == initialWidth &&
                canvas.NaturalSize.Width == compact.Width && canvas.NaturalSize.Height < sizes[0].Height);
            canvas.Apply(item with { VisibleColumns = ["rdamage"] }, skin);
            check(key + "_fewer_columns_compact", canvas.NaturalSize.Width < initialWidth);
        }
    }

    private static void CheckPlacement(AvatarCache avatars, IReadOnlyList<OverlaySettings> defaults, EvidenceObject damage,
        Action<string, bool> check, string preview)
    {
        DrawingVisual visual = new();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.SlateGray, null, new(0, 0, 1920, 1052));
            foreach (var area in new Rect[] { new(0, 0, 1920, 1052), new(0, 24, 1280, 680),
                new(0, 0, 960, 510), new(-3440, 0, 3440, 1400) })
            {
                List<Rect> occupied = [];
                foreach (var entry in defaults)
                {
                    if (OverlayPlacement.Default(entry, area) is not { } preset) continue;
                    var skin = NativeSkins.Builtin(entry.SourceValue);
                    var canvas = new OverlayCanvas(avatars).Apply(entry, skin);
                    canvas.Receive(skin.HasDamage ? damage : HudSamples.Example(entry.SourceValue));
                    var minimum = new Size(OverlayDrawing.Parameter(skin.Window, "min_width", 80),
                        OverlayDrawing.Parameter(skin.Window, "min_height", 36));
                    var bounds = new Rect(new Point(preset.Left, preset.Top),
                        OverlayPlacement.Fit(canvas.NaturalSize, preset.Scale, minimum, area.Size));
                    check($"default_{area.Width}_{occupied.Count}_fits", area.Contains(bounds) && !occupied.Any(bounds.IntersectsWith));
                    occupied.Add(bounds);
                    if (area.Width != 1920) continue;
                    canvas.ArrangeSurface(bounds.Size);
                    draw.PushTransform(new TranslateTransform(bounds.Left, bounds.Top));
                    draw.PushOpacity(canvas.WindowOpacity);
                    canvas.DrawContents(new WpfOverlayDrawContext(draw));
                    draw.Pop(); draw.Pop();
                }
                check($"default_{area.Width}_groups", occupied.Count == 6 && occupied[0].Right < occupied[1].Left &&
                    occupied[0].Bottom < occupied[2].Top && occupied[2].Bottom < occupied[5].Top &&
                    occupied[1].Bottom < occupied[3].Top && occupied[3].Bottom < occupied[4].Top);
            }
        }
        RenderTargetBitmap bitmap = new(1920, 1052, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(preview);
        encoder.Save(file);
    }
}
