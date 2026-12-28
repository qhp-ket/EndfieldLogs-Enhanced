using System.IO;
using System.Windows;
using EndfieldLogs.Runtime.History;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    private static void VerifyEnergy(string root, string output, Action<string, bool> check)
    {
        static EvidenceObject Parse(string json) => (EvidenceObject)EvidenceJson.Parse(json);
        var message = HudSamples.Damage();
        var snapshot = (EvidenceObject)message.Get("snapshot");
        var rows = BattleSummaryView.Rows(snapshot);
        check("energy_totals_signed_net", rows[0].Energy?.Efficiency(rows[0].RDamage) == 75000 &&
            rows[1].Net == -2.5 && rows[2].Energy?.Efficiency(rows[2].Damage) is null);
        check("heavy_execution_separate", rows[0].HeavyExecution == .78 && rows[0].Net == 1.2);
        static Rect[] Marks(DrawingVisual image) => image.Drawing.Children.OfType<GeometryDrawing>()
            .Where(d => d.Brush == OverlayDrawing.Brush("#b516242c")).Select(d => d.Bounds).ToArray();
        foreach (bool moreRecovery in new[] { true, false })
        {
            var totals = moreRecovery ? new EnergyTotals(1, 1.5, .5, 0) : new EnergyTotals(1, .5, 1.5, 0);
            EnergyStrip surplus = new(totals, "", "");
            DrawingVisual image = new();
            using (var dc = image.RenderOpen())
                surplus.Draw(new WpfOverlayDrawContext(dc), new(8, 0, 372, 18), surplus.Extent, 160, new(Parse("{}"), Parse("{}")), 1);
            var parts = image.Drawing.Children.OfType<GeometryDrawing>()
                .Where(d => d.Geometry is RectangleGeometry && d.Bounds.Height == 4 && d.Bounds.Width > 2).Select(d => d.Bounds).ToArray();
            check("energy_surplus_left_aligned_" + moreRecovery, parts.Length == 3 && parts[0].Left == parts[1].Left &&
                parts[0].Width == 100 && parts[1].Right == parts[2].Left && parts[2].Right == 208);
            var marks = Marks(image);
            var longest = parts[moreRecovery ? 2 : 1];
            check("energy_ticks_follow_longest_gain_" + moreRecovery, marks is [{ Height: 2 }, { Height: 4 }, { Height: 2 }]
                && marks.All(mark => longest.Contains(mark)) && marks[0].Left + marks[0].Width / 2 == longest.Left + 50
                && marks[1].Left + marks[1].Width / 2 == longest.Left + 100);
        }
        check("energy_only_heavy_hidden", EnergyStrip.Create(Parse("""{"energy":{"heavy_execution":78}}"""), "total_rd") is null);
        var avatars = new AvatarCache(root);
        void Save(Visual visual, Size size, string name)
        {
            RenderTargetBitmap bitmap = new((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            PngBitmapEncoder png = new(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.ChangeExtension(output, name + ".png")); png.Save(file);
        }
        var ordinary = (EvidenceObject)EvidenceJson.Clone(message);
        foreach (var player in EvidenceView.Rows(((EvidenceObject)ordinary.Get("snapshot")).Get("participants")))
        {
            var fields = (Dictionary<string, EvidenceValue>)((EvidenceObject)player.Get("rdmg_sources")).Fields;
            fields["attacker"] = new EvidenceReal(OverlayDrawing.Number(player.Get("total_rd"))!.Value -
                OverlayDrawing.Number(fields["support"])!.Value);
            fields.Remove("resource");
        }
        foreach (var (mode, theme) in new[] { ("rdps", "dark"), ("dps", "dark"), ("ordinary", "dark"),
            ("light", "light"), ("endfield", "endfield"), ("transparent", "transparent") })
        {
            var metric = mode == "dps" ? "dps" : "rdps";
            var settings = Parse($$"""{"show_character_avatars":"off","theme":"{{theme}}","bar_mode":"{{metric}}"}""");
            DamageOverlay overlay = new(); overlay.Configure(settings, Parse("{}")); overlay.Receive(message);
            if (mode == "ordinary") check("resource_off_refreshes_bar", overlay.Receive(ordinary));
            var layout = overlay.Measure(1);
            var tips = layout.Hits.Where(hit => hit.Text.Contains("净消耗")).ToArray();
            check("energy_strip_" + mode, tips.Length == 3 && !tips[0].Text.Contains("重击") && !tips[0].Text.Contains("处决") && tips[0].Text.Contains(metric == "rdps" ? "rDMG" : "DMG")
                && tips[0].Text.Contains((metric == "rdps" ? 75000 : 100000).ToString("N2")) && tips[2].Text.Contains("—"));
            check("contribution_tip_" + mode, layout.Hits.Any(h => h.Text.Contains("伤害者区") && h.Text.Contains("拐区") &&
                (mode == "ordinary" ? !h.Text.Contains("资源区") :
                    h.Text.Contains("资源区") && h.Text.Contains(10000d.ToString("N2")))) && tips[0].Text.Contains("黄绿色为返还"));
            DrawingVisual drawing = new();
            using (var dc = drawing.RenderOpen())
            {
                Rect area = new(new Point(), layout.Size);
                dc.DrawRectangle(new OverlayPalette(settings, Parse("{}"))["background"], null, area);
                overlay.Draw(new WpfOverlayDrawContext(dc), area, layout, 1, avatars, 1);
            }
            var bars = drawing.Drawing.Children.OfType<GeometryDrawing>().Where(d =>
                d.Geometry is RectangleGeometry && d.Brush is SolidColorBrush b && b.Color.A is 0x55 or 0x62).ToArray();
            check("contribution_colors_" + mode, mode == "dps" ? bars.Length == 0 :
                mode == "ordinary" ? bars.Length == 6 && bars.All(b => b.Brush != OverlayDrawing.Brush("#5548CF86")) :
                bars.Length == 8 && bars[0].Brush == OverlayDrawing.Brush("#55FA6468") &&
                bars[1].Brush == OverlayDrawing.Brush("#62FFAB41") && bars[2].Brush == OverlayDrawing.Brush("#5548CF86") &&
                Math.Abs(bars[0].Bounds.Width / bars[1].Bounds.Width - 62d / 18) < 1e-6
                && Math.Abs(bars[2].Bounds.Right - (layout.Size.Width - 8)) < 1e-6);
            var rectangles = drawing.Drawing.Children.OfType<GeometryDrawing>().Where(d => d.Geometry is RectangleGeometry).ToArray();
            var parts = rectangles.Where(d => d.Bounds.Height == 4 && d.Bounds.Width > 2).ToArray();
            static bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;
            check("energy_proportions_" + mode, parts.Length == 6 && parts.Take(3).Select(d => d.Brush).Distinct().Count() == 3 &&
                parts[0].Bounds.Bottom < parts[1].Bounds.Top && Near(parts[1].Bounds.Right, parts[2].Bounds.Left) &&
                Near(parts[0].Bounds.Right, parts[2].Bounds.Right) &&
                Near(parts[0].Bounds.Width / parts[1].Bounds.Width, 200d / 50) &&
                Near(parts[2].Bounds.Width / parts[1].Bounds.Width, 30d / 50));
            check("energy_recovery_only_and_balanced_" + mode, parts.Length == 6 &&
                parts[3].Brush == parts[2].Brush && Near(parts[3].Bounds.Left, parts[0].Bounds.Left) &&
                Near(parts[3].Bounds.Width / parts[0].Bounds.Width, 250d / 200) &&
                Near(parts[4].Bounds.Left, parts[0].Bounds.Left) && Near(parts[4].Bounds.Left, parts[5].Bounds.Left) &&
                Near(parts[4].Bounds.Width, parts[5].Bounds.Width) && Near(parts[4].Bounds.Width * 2, parts[0].Bounds.Width));
            var marks = Marks(drawing);
            check("energy_ticks_one_segment_per_actor_" + mode, parts.Length == 6 && marks.Length == 11 &&
                marks.Count(m => m.Height == 4) == 5 && marks.Count(m => m.Height == 2) == 6 &&
                marks.Count(m => parts[0].Bounds.Contains(m)) == 4 && marks.Count(m => parts[3].Bounds.Contains(m)) == 5 &&
                marks.Count(m => parts[4].Bounds.Contains(m)) == 2);
            check("energy_outline_" + mode, parts.Length == 6 && parts.All(p => rectangles.Any(d =>
                d.Bounds.Height is > 4 and <= 7 && d.Bounds.Contains(p.Bounds))));
            Save(drawing, layout.Size, "energy-" + mode);
        }

        var (series, changes) = EnergyCurve.Build(snapshot, null);
        check("energy_segments_connect_at_both_ends", changes.GroupBy(c => c.Time).All(group =>
            series.Segments.Single(segment => segment.End == group.Key).EndValue == group.First().Before &&
            series.Segments.Single(segment => segment.Start == group.Key).StartValue == group.Last().After));
        check("energy_exact_signed_steps", changes.Select(c => c.After - c.Before).SequenceEqual(new double?[] { -100, 50, 35, 50, -100 })
            && changes[1].Before == 124 && changes[1].After == changes[2].Before && changes[2].After == 209);
        var (limited, gains) = EnergyCurve.Build(Parse("""
            {"battle":{"duration_ms":4000},"atb_events":[{"ts_ms_from_start":0,"value":290,"recovery_speed":0}],
             "energy_events":[{"ts_ms_from_start":1000,"kind":"recovered","amount":50},
                              {"ts_ms_from_start":1000,"kind":"heavy_execution","amount":20}]}
            """), null);
        check("energy_estimated_gain_capped", gains is [{Before: 290, After: 300, Delta: 50, Capped: true},
            {Before: 300, After: 300, Delta: 20, Capped: true}] && limited.Segments.Last().StartValue == 300);
        var (passive, _) = EnergyCurve.Build(Parse("""
            {"battle":{"duration_ms":4000},"atb_events":[{"ts_ms_from_start":0,"value":290,"recovery_speed":10}]}
            """), null);
        check("energy_passive_cap_plateau", passive.Segments is [{End: 1000}, {Rate: 0, EndValue: 300}]);
        var (capped, _) = EnergyCurve.Build(Parse("""
            {"battle":{"duration_ms":4000},"atb_events":[{"ts_ms_from_start":0,"value":290,"recovery_speed":10}],
             "energy_events":[{"ts_ms_from_start":3000,"kind":"spent","amount":100}]}
            """), null);
        check("energy_cap_plateau", capped.Segments[0].End == 1000 && capped.Segments[1].EndValue == 300 &&
            capped.Segments[1].Rate == 0 && capped.Segments[2].StartValue == 200);
        var (costSeries, costs) = EnergyCurve.Build(Parse("""
            {"battle":{"duration_ms":3000},
             "atb_events":[{"ts_ms_from_start":0,"value":150,"recovery_speed":8}],
             "casts":[{"ts_ms_from_start":1000,"skill_key":"test_normal_skill"}],
             "energy_events":[{"ts_ms_from_start":1000,"kind":"spent","amount":50}]}
            """), Parse("""{"skills":{"test_normal_skill":{"cost":50}}}"""));
        check("energy_half_bar_deducted_once", costs.Single().Before == 158 && costs.Single().After == 108 &&
            costSeries.Segments.Single(s => s.Start == 1000).EndValue == 108 &&
            costSeries.Segments.Last().EndValue == 120);
        check("energy_no_invented_balance", EnergyCurve.Build(Parse("""
            {"energy_events":[{"ts_ms_from_start":100,"kind":"spent","amount":100}]}
            """), null).Changes.Single().Before == null);
        BattleTimeline timeline = new(snapshot);
        timeline.Configure("", false, 1, 1, false); timeline.FitToWindow(1000);
        timeline.SetViewport(0, 0, 1000, 600); timeline.ApplyPresentation(avatars, 100, false, 100, true);
        timeline.Measure(new Size(1000, double.PositiveInfinity));
        timeline.Arrange(new Rect(new Point(), timeline.DesiredSize)); timeline.UpdateLayout();
        Save(timeline, timeline.RenderSize, "energy-axis");
        var areaPlot = timeline.EnergyArea;
        check("energy_track_height", areaPlot.Height == 160);
        timeline.ApplyPresentation(avatars, 100, false, 100, false);
        timeline.UpdateLayout();
        Save(timeline, timeline.RenderSize, "energy-axis-light");
        var strike = timeline.ObservationTooltip(new Point(areaPlot.X + areaPlot.Width * .5, areaPlot.Y + 30));
        check("heavy_execution_timeline", strike.Contains("重击／处决") && strike.Contains("弭弗"));
        var hover = timeline.ObservationTooltip(new Point(areaPlot.X + areaPlot.Width * .3 + 4, areaPlot.Y + 30));
        check("energy_overlapping_events_hover", hover.Contains("弭弗") && hover.Contains("返还") && hover.Contains("骏卫") && hover.Contains("恢复"));
    }
}
