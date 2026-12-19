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
             "participants":[{"character_key":"chr_0031_mifu","character_name":"弭弗","total_damage":120000,"total_rd":90000,"crit_rate":0.33,
                "energy":{"spent":200,"refunded":50,"recovered":30,"heavy_execution":78}},
               {"character_key":"chr_0029_pograni","character_name":"骏卫","total_damage":70000,"total_rd":85000,"crit_rate":0.16,
                "energy":{"spent":100,"refunded":0,"recovered":150}},
               {"character_key":"chr_0005_chen","character_name":"陈千语","total_damage":50000,"total_rd":65000,"crit_rate":0.28,
                "energy":{"spent":100,"refunded":0,"recovered":100}}],
             "atb_events":[{"ts_ms_from_start":0,"value":200,"recovery_speed":8},{"ts_ms_from_start":3000,"value":150,"recovery_speed":8}],
             "energy_events":[{"ts_ms_from_start":1000,"kind":"spent","character_key":"chr_0031_mifu","amount":100},
                {"ts_ms_from_start":3000,"kind":"refunded","character_key":"chr_0031_mifu","amount":50},
                {"ts_ms_from_start":3000,"kind":"recovered","character_key":"chr_0029_pograni","amount":35},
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
        foreach (var mode in new[] { "rdps", "dps" })
        {
            var settings = Parse($$"""{"show_character_avatars":"off","theme":"dark","bar_mode":"{{mode}}"}""");
            DamageOverlay overlay = new(); overlay.Configure(settings, Parse("{}")); overlay.Receive(message);
            var layout = overlay.Measure(1);
            var tips = layout.Hits.Where(hit => hit.Text.Contains("净消耗")).ToArray();
            check("energy_strip_" + mode, tips.Length == 3 && !tips[0].Text.Contains("重击") && !tips[0].Text.Contains("处决") && tips[0].Text.Contains(mode == "rdps" ? "rDMG" : "DMG")
                && tips[0].Text.Contains((mode == "rdps" ? 75000 : 100000).ToString("N2")) && tips[2].Text.Contains("—"));
            DrawingVisual drawing = new();
            using (var dc = drawing.RenderOpen())
            {
                Rect area = new(new Point(), layout.Size);
                dc.DrawRectangle(new OverlayPalette(settings, Parse("{}"))["background"], null, area);
                overlay.Draw(new WpfOverlayDrawContext(dc), area, layout, 1, avatars, 1);
            }
            Save(drawing, layout.Size, "energy-" + mode);
        }

        BattleTimeline timeline = new(snapshot);
        timeline.Configure("", false, 1, 1, false); timeline.FitToWindow(1000);
        timeline.SetViewport(0, 0, 1000, 600); timeline.ApplyPresentation(avatars, 100, false, 100, true);
        timeline.Measure(new Size(1000, double.PositiveInfinity));
        timeline.Arrange(new Rect(new Point(), timeline.DesiredSize)); timeline.UpdateLayout();
        Save(timeline, timeline.RenderSize, "energy-axis");
        var areaPlot = timeline.EnergyArea;
        var strike = timeline.ObservationTooltip(new Point(areaPlot.X + areaPlot.Width * .5, areaPlot.Y + 30));
        check("heavy_execution_timeline", strike.Contains("重击／处决") && strike.Contains("弭弗"));
        var hover = timeline.ObservationTooltip(new Point(areaPlot.X + areaPlot.Width * .3 + 4, areaPlot.Y + 30));
        check("energy_overlapping_events_hover", hover.Contains("弭弗") && hover.Contains("返还") && hover.Contains("骏卫") && hover.Contains("恢复"));
    }
}
