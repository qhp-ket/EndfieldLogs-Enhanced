using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Vision;

namespace EndfieldLogs.Desktop.Verification;

// Each run uses a fresh process and the same resident images. No live capture or simulation of user input.
internal static class HudBenchmark
{
    private sealed record Plan(int Mode, string[] Frames, string[] Squad, int Height = 1080, int Seconds = 8);
    private static long Tick => Stopwatch.GetTimestamp();
    private static double Millis(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;
    private static VisionPixels Image(string path, int height)
    {
        using var file = File.OpenRead(path);
        BitmapImage bitmap = new();
        bitmap.BeginInit();
        bitmap.StreamSource = file;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelHeight = height;
        bitmap.EndInit();
        var source = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int stride = source.PixelWidth * 4;
        byte[] bytes = new byte[checked(stride * source.PixelHeight)];
        source.CopyPixels(bytes, stride, 0);
        return new(bytes, source.PixelWidth, source.PixelHeight, stride);
    }

    private sealed class Replay(VisionPixels[] frames) : IVisionCaptureBackend
    {
        private long start = Tick, last = -1;
        public int Owners, Acquired, Released;
        public long SourceStamp, AcquireStamp;
        public readonly List<(long Time, double Elapsed)> Processing = [];
        public volatile bool Moving;
        public VisionTargets Discover(string executable) => new([1], 1);
        public void SetTarget(long? target) { }
        public VisionCaptureFrame? AcquireLatest()
        {
            var stamp = Tick;
            var index = (long)(Millis(start, stamp) / 50);
            if (last == index) return null;
            last = index;
            var frame = frames[Moving ? index / 2 % frames.Length : 0];
            var source = start + index * Stopwatch.Frequency / 20;
            Acquired++;
            return new(frame, new(0, 0, frame.Width, frame.Height), index, source / (double)Stopwatch.Frequency, 1, () =>
            {
                Processing.Add((stamp, Millis(stamp, Tick)));
                Released++;
                Interlocked.Exchange(ref AcquireStamp, stamp);
                Interlocked.Exchange(ref SourceStamp, source);
            });
        }
        public void Dispose() { }
    }

    private sealed class DrawStats
    {
        private long draw;
        internal long Acquire, Source;
        internal readonly List<double> Draws = [], Latency = [], Latest = [];
        public void Stage(OverlayWindow.RenderStage stage)
        {
            if (stage == OverlayWindow.RenderStage.Draw) draw = Tick;
            if (stage != OverlayWindow.RenderStage.Complete) return;
            var now = Tick;
            Draws.Add(Millis(draw, now));
            if (Source == 0) return; // Animation only.
            Latency.Add(Millis(Source, now));
            Latest.Add(Millis(Acquire, now));
            Source = 0;
        }
    }

    private static object? Distribution(IEnumerable<double> values)
    {
        var a = values.Order().ToArray();
        if (a.Length == 0) return null;
        return new { count = a.Length, p50 = a[(a.Length - 1) / 2], p95 = a[(int)Math.Ceiling(a.Length * .95) - 1], mean = a.Average() };
    }

    internal static int Run(string input, string output)
    {
        var plan = JsonSerializer.Deserialize<Plan>(File.ReadAllBytes(input))!;
        var modules = (HudModules)plan.Mode;
        if (plan.Mode is not (0 or 1 or 3 or 7) || plan.Frames.Length is < 1 or > 64 || plan.Seconds is < 1 or > 120)
            throw new InvalidDataException("无效的视觉基准输入");
        var frames = plan.Frames.Select(f => Image(Path.Combine(Path.GetDirectoryName(input)!, f), plan.Height)).ToArray();
        Replay replay = new(frames);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var dispatcher = app.Dispatcher;
        var exit = 1;
        dispatcher.BeginInvoke(new Action(async () =>
        {
            using var process = Process.GetCurrentProcess();
            using var graphics = modules == HudModules.None ? null : new OverlayGraphicsDevice();
            List<OverlayWindow> windows = [];
            OverlayFeed feed = new();
            var stats = new DrawStats();
            var queued = 0;
            var service = new VisionService(() => { replay.Owners++; return replay; }, "replay");
            void Notify()
            {
                if (Interlocked.Exchange(ref queued, 1) != 0) return;
                dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
                {
                    Interlocked.Exchange(ref queued, 0);
                    bool changed = false;
                    if (service.TakeSnapshot() is { } combo) changed |= feed.Receive(combo);
                    foreach (var extra in service.TakeHud()) changed |= feed.Receive(extra);
                    if (!changed) return;
                    stats.Acquire = Interlocked.Read(ref replay.AcquireStamp);
                    stats.Source = Interlocked.Read(ref replay.SourceStamp);
                }));
            }
            try
            {
                BenchmarkWindow.Check();
                var avatars = new AvatarCache(ProductApplication.ResolveRoot());
                foreach (var (flag, module) in new[] { (HudModules.Combo, "combo_skill"), (HudModules.Ultimate, "ultimate"),
                             (HudModules.Resources, "special_resource") })
                {
                    if (!modules.HasFlag(flag)) continue;
                    var entry = new OverlaySettings { SourceValue = module, Id = module, Hidden = true, Enabled = true };
                    var window = new OverlayWindow(entry, NativeSkins.Builtin(module), avatars, _ => { }, graphics);
                    windows.Add(window);
                    window.Show();
                }
                feed.Changed += (_, m) => { foreach (var w in windows) w.Canvas.Receive(m); };
                service.SetModules(modules);
                service.SetIdentity(plan.Squad.Select((k, i) => new VisionMember(i, k, UltimateRules.Find(k)?.Name ?? "", Potential: 0)).ToArray());
                service.SnapshotAvailable += Notify;
                await service.SetEnabledAsync(modules != 0);
                replay.Moving = true;
                await Task.Delay(5000);
                replay.Moving = false;
                await Task.Delay(1300);
                int staticDraws = 0;
                foreach (var w in windows) w.RenderStageChanged = s => { if (s == OverlayWindow.RenderStage.Complete) staticDraws++; };
                var first = process.TotalProcessorTime;
                var idle = Tick;
                await Task.Delay(4000);
                var stillCpu = 100 * (process.TotalProcessorTime - first).TotalMilliseconds / Millis(idle, Tick);
                foreach (var w in windows) w.RenderStageChanged = stats.Stage;
                var from = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var cpu = process.TotalProcessorTime;
                var bytes = GC.GetTotalAllocatedBytes();
                var start = Tick;
                replay.Moving = true;
                await Task.Delay(plan.Seconds * 1000);
                var finish = Tick;
                var to = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var activeCpu = 100 * (process.TotalProcessorTime - cpu).TotalMilliseconds / Millis(start, finish);
                var allocation = GC.GetTotalAllocatedBytes() - bytes;
                process.Refresh();
                var rss = process.WorkingSet64;
                var memory = process.PrivateMemorySize64;
                var surfaces = windows.Select(w => new { w.Entry.Id, w.Width, w.Height, w.HardwareRendering }).ToArray();
                foreach (var w in windows) w.RenderStageChanged = null;
                service.SnapshotAvailable -= Notify;
                await service.SetEnabledAsync(false);
                BenchmarkWindow.Check();
                if (replay.Acquired != replay.Released || replay.Owners != (modules == 0 ? 0 : 1) ||
                    modules != 0 && (replay.Acquired == 0 || stats.Latency.Count == 0))
                    throw new InvalidOperationException("捕获所有权或绘制样本无效");
                File.WriteAllText(output, JsonSerializer.Serialize(new
                {
                    mode = plan.Mode, from, to, cpu_one_core_percent = activeCpu, still_one_core_percent = stillCpu,
                    rss, private_bytes = memory, allocated = allocation, staticDraws, surfaces,
                    resident_frames = frames.Length, frame_bytes = frames.Sum(f => (long)f.Width * f.Height * 4),
                    replay.Owners, replay.Acquired, replay.Released,
                    analysis_ms = Distribution(replay.Processing.Where(t => t.Time >= start && t.Time < finish).Select(t => t.Elapsed)),
                    draw_ms = Distribution(stats.Draws), acquire_to_first_submit_ms = Distribution(stats.Latest),
                    replay_to_first_submit_ms = Distribution(stats.Latency),
                }));
                exit = 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally
            {
                service.SnapshotAvailable -= Notify;
                await service.DisposeAsync();
                foreach (var window in windows) window.DisposeWindow();
                app.Shutdown();
            }
        }));
        app.Run();
        GC.KeepAlive(frames);
        return exit;
    }
}
