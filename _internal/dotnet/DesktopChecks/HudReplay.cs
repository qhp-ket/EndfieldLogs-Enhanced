using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EndfieldLogs.Runtime.Vision;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Desktop.Verification;

// A local plan supplies paths and identities. No fixtures or game screenshots in the application.
internal static class HudReplay
{
    internal sealed record Row(string File, string[]? Squad = null, int? Active = null, int Height = 0, string Mode = "auto",
        string? Clip = null, double Time = 0, int Width = 0, int StripHeight = 0);

    internal static int Run(string path, string destination)
    {
        var plan = JsonSerializer.Deserialize<Row[]>(File.ReadAllBytes(path))!;
        using var output = new StreamWriter(destination);
        using var video = plan.Any(row => row.Width > 0) ? Console.OpenStandardInput() : Stream.Null;
        byte[] buffer = [];
        HudAnalyzer hud = new(); VisionEngine combo = new();
        string? clip = null; long frameId = 0;
        foreach (var row in plan)
        {
            int w = row.Width, h = row.Height;
            if (w > 0)
            {
                // Optional BGRA stream from an external offline decoder. Missing upper rows are black.
                var size = checked(w * h * 4);
                if (buffer.Length != size) buffer = new byte[size];
                var start = row.StripHeight > 0 ? checked((h - row.StripHeight) * w * 4) : 0;
                video.ReadExactly(buffer.AsSpan(start));
            }
            else
            {
                using var input = File.OpenRead(Path.Combine(Path.GetDirectoryName(path)!, row.File));
                BitmapImage source = new();
                source.BeginInit();
                source.CacheOption = BitmapCacheOption.OnLoad;
                source.StreamSource = input;
                if (row.Height > 0) source.DecodePixelHeight = row.Height;
                source.EndInit();
                var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                w = bitmap.PixelWidth; h = bitmap.PixelHeight;
                if (buffer.Length < checked(w * h * 4)) buffer = new byte[checked(w * h * 4)];
                bitmap.CopyPixels(buffer, checked(w * 4), 0);
            }
            int stride = checked(w * 4);
            VisionPixels pixels = new(buffer, w, h, stride);
            var area = VisionLayout.GameArea(pixels, new(0, 0, w, h));
            var view = new HudSpace(pixels, area, Math.Min(area.Height / 2160d, area.Width / 3840d));
            var dials = Enum.GetValues<HudLayout>().ToDictionary(l => l.ToString(), l =>
                Enumerable.Range(0, 4).Select(i => UltimateDial.Read(view, l, i)).ToArray());
            var panels = Enum.GetValues<HudLayout>().Select(layout => SquadPanel.Read(view, layout)).ToArray();
            var counters = new List<CounterValue>();
            for (int i = 0; i < row.Squad?.Length; i++)
                new ResourceIcons(view, row.Active == i ? null : i).Read(row.Squad[i], true, counters);
            var lasting = HudTimers.Ultimate(view);
            var timers = row.Squad?.Select((k,i) => HudTimers.Skill(view, HudLayout.Keyboard, i, k)).ToArray();
            var located = HudFrame.Locate(pixels, area, row.Mode, true);
            var resourceOnly = HudFrame.Locate(pixels, area, row.Mode, false);
            if (row.Clip is null || clip != row.Clip)
            {
                hud = new(); combo = new(); clip = row.Clip;
            }
            var squad = (row.Squad ?? []).Select((key, i) => new VisionMember(i, key, key))
                .Where(member => member.CharacterKey.Length > 0).ToDictionary(member => member.Slot);
            if (clip is null)
                hud.Analyze(pixels, area, row.Time, row.Time, row.Mode, HudModules.Vision, squad, HudCalibration.Empty);
            var result = hud.Analyze(pixels, area, row.Time + .05, row.Time + .05, row.Mode, HudModules.Vision, squad, HudCalibration.Empty);
            using var separate = row.Clip is null ? JsonDocument.Parse(TraceData.Json(
                new HudAnalyzer().Analyze(pixels, area, 0, 0, row.Mode, HudModules.Resources, squad, HudCalibration.Empty).Resources!)) : null;
            if (clip is null)
            {
                combo.AnalyzeArea(pixels, area, row.Time - .1, ++frameId);
                combo.AnalyzeArea(pixels, area, row.Time - .05, ++frameId);
            }
            var cd = combo.AnalyzeArea(pixels, area, row.Time, ++frameId);
            using var charge = JsonDocument.Parse(TraceData.Json(result.Ultimate!));
            using var readings = JsonDocument.Parse(TraceData.Json(result.Resources!));
            using var slots = JsonDocument.Parse(TraceData.Json(cd));
            output.WriteLine(JsonSerializer.Serialize(new
            {
                row.File, w, h, dials, panels, counters, lasting, timers, row.Time,
                selected = located?.Panel, alone = resourceOnly?.Panel,
                charge = charge.RootElement, readings = readings.RootElement, independent = separate?.RootElement, combo = slots.RootElement.GetProperty("slots"),
            }));
        }
        return 0;
    }
}
