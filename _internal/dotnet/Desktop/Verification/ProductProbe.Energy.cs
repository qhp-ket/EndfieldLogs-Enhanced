using System.IO;
using System.Windows;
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
        var message = Parse("""
            {"type":"analysis_summary","snapshot":{"battle":{"duration_ms":10000,"total_damage":240000,"total_dps":24000},
             "participants":[{"character_key":"chr_0031_mifu","character_name":"弭弗","total_damage":120000,"total_rd":90000,"rdmg_sources":{"attacker":62000,"support":18000,"resource":10000},"crit_rate":0.33,
                "energy":{"spent":200,"refunded":50,"recovered":30,"heavy_execution":78}},
               {"character_key":"chr_0029_pograni","character_name":"骏卫","total_damage":70000,"total_rd":85000,"rdmg_sources":{"attacker":28000,"support":57000,"resource":0},"crit_rate":0.16,
                "energy":{"spent":100,"refunded":0,"recovered":150}},
               {"character_key":"chr_0005_chen","character_name":"陈千语","total_damage":50000,"total_rd":65000,"rdmg_sources":{"attacker":25000,"support":10000,"resource":30000},"crit_rate":0.28,
                "energy":{"spent":100,"refunded":0,"recovered":100}}],
             "atb_events":[{"ts_ms_from_start":0,"value":200,"recovery_speed":8},{"ts_ms_from_start":3000,"line_no":8,"value":174,"recovery_speed":8},
                {"ts_ms_from_start":3000,"line_no":9,"value":209,"recovery_speed":8}],
             "energy_events":[{"ts_ms_from_start":1000,"kind":"spent","character_key":"chr_0031_mifu","amount":100},
                {"ts_ms_from_start":3000,"line_no":8,"kind":"refunded","character_key":"chr_0031_mifu","amount":50},
                {"ts_ms_from_start":3000,"line_no":9,"kind":"recovered","character_key":"chr_0029_pograni","amount":35},
                {"ts_ms_from_start":5000,"kind":"heavy_execution","character_key":"chr_0031_mifu","amount":50},
                {"ts_ms_from_start":6000,"kind":"spent","character_key":"chr_0005_chen","amount":100}]}}
            """);
        var snapshot = (EvidenceObject)message.Get("snapshot");
        var rows = BattleSummaryView.Rows(snapshot);
        check("energy_totals_signed_net", rows[0].Energy?.Efficiency(rows[0].RDamage) == 75000 &&
            rows[1].Net == -.5 && rows[2].Energy?.Efficiency(rows[2].Damage) is null);
        check("heavy_execution_separate", rows[0].HeavyExecution == .78 && rows[0].Net == 1.2);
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
        foreach (var mode in new[] { "rdps", "dps", "ordinary" })
        {
            var metric = mode == "dps" ? "dps" : "rdps";
            var settings = Parse($$"""{"show_character_avatars":"off","theme":"dark","bar_mode":"{{metric}}"}""");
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
            Save(drawing, layout.Size, "energy-" + mode);
        }

        var (series, changes) = EnergyCurve.Build(snapshot, null);
        check("energy_segments_connect_at_both_ends", changes.GroupBy(c => c.Time).All(group =>
            series.Segments.Single(segment => segment.End == group.Key).EndValue == group.First().Before &&
            series.Segments.Single(segment => segment.Start == group.Key).StartValue == group.Last().After));
        check("energy_exact_signed_steps", changes.Select(c => c.After - c.Before).SequenceEqual(new double?[] { -100, 50, 35, 50, -100 })
            && changes[1].Before == 124 && changes[1].After == changes[2].Before && changes[2].After == 209);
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
