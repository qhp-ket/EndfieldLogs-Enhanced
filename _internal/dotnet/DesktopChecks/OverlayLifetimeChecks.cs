using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Native.Windows;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Desktop.Verification;

/// <summary>Bounded ownership checks with desktop-transparent, nonactivating product windows. No capture or input.</summary>
internal static class OverlayLifetimeChecks
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    private static OverlayGraphicsDevice? Graphics(OverlayManager manager) => (OverlayGraphicsDevice?)typeof(OverlayManager)
        .GetField("graphics", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(manager);

    internal static int Run(string output)
    {
        output = Path.GetFullPath(output); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var temporary = Directory.CreateTempSubdirectory("endfield-overlay-lifetime-");
        Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Dictionary<string, object?> checks = [];
        List<string> diagnostics = [];
        void Check(string name, bool value) { checks[name] = value; if (!value) throw new InvalidOperationException(name); }
        static bool ContentFills(Size size, Size natural)
        {
            var scale = Math.Min(size.Width / natural.Width, size.Height / natural.Height);
            return size.Width - natural.Width * scale < 1.01 && size.Height - natural.Height * scale < 1.01;
        }
        void InputUntouched(string phase)
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var process);
            Check(phase + "_no_activation_or_capture", process != Environment.ProcessId && GetCapture() == 0);
        }
        var exit = 1;
        try
        {
            InputUntouched("before");
            SettingsCodec codec = new(new(temporary.FullName));
            var settings = codec.Decode(new(new Dictionary<string, EndfieldLogs.Core.Compatibility.EvidenceValue>())) with
            {
                Overlays = [new() { Id = "damage", Enabled = false, Hidden = true, Theme = "dark" },
                    new() { Id = "mask", SourceValue = "uid_mask", Enabled = false, Hidden = true }],
            };
            SettingsStore store = new(settings, codec);
            using OverlayManager manager = new(store, diagnostics.Add);
            manager.Sync();
            Check("disabled_overlays_allocate_no_factories", Graphics(manager) is null && manager.Windows.Count == 0);
            manager.Receive(OverlayProductProbe.Summary("lifetime", 1));
            store.Update(current => current with { Overlays = current.Overlays.Select(entry => entry with { Enabled = true }).ToArray() });
            manager.Sync();
            var graphics = Graphics(manager)!;
            var windows = manager.Windows.Values.Select(window => window.Handle).ToArray();
            Check("enabled_instances_share_live_factories", windows.Length == 2 && graphics.Shapes.NativePointer != 0 && graphics.Text.NativePointer != 0);
            foreach (var window in manager.Windows.Values)
            {
                var styles = (long)WindowInterop.GetWindowLong(window.Handle, WindowInterop.ExtendedStyle);
                Check(window.Entry.Id + "_desktop_hidden_nonactivating_input_transparent", window.IsVisible && !window.DesktopVisible
                    && (styles & WindowInterop.NoActivate) != 0 && (styles & WindowInterop.Transparent) != 0);
            }
            InputUntouched("enabled");
            var expected = manager.Windows["damage"].Canvas.Arranged.Single().Layout.Hits.ToArray();
            manager.Update("mask", entry => entry with { Enabled = false });
            Check("remaining_window_keeps_shared_factories", manager.Windows.Count == 1 && ReferenceEquals(Graphics(manager), graphics)
                && graphics.Shapes.NativePointer != 0 && graphics.Text.NativePointer != 0);
            manager.Update("damage", entry => entry with { Enabled = false });
            Check("last_disabled_window_releases_factories", manager.Windows.Count == 0 && Graphics(manager) is null
                && graphics.Shapes.NativePointer == 0 && graphics.Text.NativePointer == 0);
            Check("disabled_hwnds_destroyed_and_demand_released", windows.All(window => !IsWindow(window)) && manager.Requirements.Count == 0);
            InputUntouched("disabled");
            manager.Update("damage", entry => entry with { Enabled = true });
            var resumed = Graphics(manager)!;
            Check("reenable_creates_new_factories_and_restores_snapshot", !ReferenceEquals(resumed, graphics) && resumed.Shapes.NativePointer != 0
                && manager.Windows["damage"].Canvas.Arranged.Single().Layout.Hits.SequenceEqual(expected)
                && manager.Requirements.SetEquals(["analysis_summary"]));
            manager.Windows["damage"].UpdateLayout();
            InputUntouched("resumed");
            var damage = manager.Windows["damage"];
            var comparison = SettingsCodec.DefaultOverlays()[1] with { Hidden = true };
            store.Update(current => current with { Overlays = [.. current.Overlays, comparison] });
            manager.Sync();
            var alternate = manager.Windows[comparison.Id];
            Check("experimental_default_starts_separately", Math.Abs(damage.Left - alternate.Left) > 10 ||
                Math.Abs(damage.Top - alternate.Top) > 10);
            Check("experimental_hidden_obs_subscription", manager.Requirements.SetEquals(["analysis_summary", "resource_attribution"]));
            manager.Update("damage", entry => entry with { ResourceAttribution = true });
            manager.Update(comparison.Id, entry => entry with { Enabled = false });
            Check("experimental_one_remaining", manager.Requirements.SetEquals(["analysis_summary", "resource_attribution"]));
            manager.Update("damage", entry => entry with { ResourceAttribution = false });
            Check("last_experimental_window_leaves", manager.Requirements.SetEquals(["analysis_summary"]));
            store.Update(current => current with { Overlays = current.Overlays.Where(entry => entry.Id != comparison.Id).ToArray() });
            manager.Sync();
            Check("damage_native_bounds_available", WindowInterop.GetWindowRect(damage.Handle, out var initial));
            var dpi = WindowInterop.GetDpiForWindow(damage.Handle) / 96d;
            var area = OverlayScreen.WorkArea(damage.Handle, dpi);
            var x = (int)Math.Round(area.Right * dpi) - (initial.Right - initial.Left) - 2;
            var y = (int)Math.Round(area.Bottom * dpi) - (initial.Bottom - initial.Top) - 2;
            Check("damage_moves_without_input", SetWindowPos(damage.Handle, 0, x, y, 0, 0, 0x0015)
                && WindowInterop.GetWindowRect(damage.Handle, out var moved) && moved.Left == x && moved.Top == y);
            damage.CommitGeometry();
            var anchor = damage.Entry.Geometry!;
            Check("move_persists_top_left", anchor.X == (int)Math.Round(x / dpi) && anchor.Y == (int)Math.Round(y / dpi));
            var originalColumns = damage.Entry.VisibleColumns;
            var originalWidth = damage.Width;
            manager.Update("damage", entry => entry with { VisibleColumns = ["damage"] });
            damage.UpdateLayout();
            Check("auto_shrink_keeps_top_left", damage.Width < originalWidth
                && WindowInterop.GetWindowRect(damage.Handle, out var smaller) && smaller.Left == x && smaller.Top == y);
            var smallerWidth = damage.Width;
            manager.Update("damage", entry => entry with { VisibleColumns = originalColumns });
            damage.UpdateLayout();
            damage.CommitGeometry();
            Check("auto_grow_keeps_top_left", damage.Width > smallerWidth
                && WindowInterop.GetWindowRect(damage.Handle, out var larger) && larger.Left == x && larger.Top == y
                && damage.Entry.Geometry is { } saved && saved.X == anchor.X && saved.Y == anchor.Y);
            const double zoom = .731;
            damage.Width = damage.Canvas.NaturalSize.Width * zoom;
            damage.CommitGeometry();
            var resized = damage.Entry.Geometry;
            var roster = HudSamples.Damage();
            var shorter = OverlayProductProbe.Summary("lifetime", 2);
            for (var cycle = 0; cycle < 5; cycle++)
            {
                damage.Canvas.Receive(roster); damage.CommitGeometry();
                damage.Canvas.Receive(shorter); damage.CommitGeometry();
            }
            Check("roster_changes_keep_zoom_and_origin", resized == damage.Entry.Geometry &&
                Math.Abs((OverlayDrawing.Number(damage.Entry.TemplateSettings.Get("_damage_window_scale")) ?? 0) - zoom) < 1e-8);
            manager.Update("damage", entry => entry with { Geometry = null, TemplateSettings = EvidenceView.Empty() });
            var preset = OverlayPlacement.Default(damage.Entry, SystemParameters.WorkArea)!.Value;
            Check("reset_repositions_damage", Math.Abs(damage.Left - preset.Left) < 1 &&
                Math.Abs(damage.Top - preset.Top) < 1);
            InputUntouched("resized");
            CheckInteraction(resumed, Check);
            store.Update(s => s with { LockAllOverlays = true, ClickThroughAllOverlays = true });
            manager.Sync();
            Check("global_overrides_apply_without_mutating_entries", damage.Locked && damage.ClickThrough &&
                !damage.Canvas.ShowClose && !damage.Entry.Locked && !damage.Entry.ClickThrough);
            manager.Update("damage", e => e with { Locked = true });
            store.Update(s => s with { LockAllOverlays = false, ClickThroughAllOverlays = false });
            manager.Sync();
            Check("global_release_restores_individual_settings", damage.Locked && !damage.ClickThrough && !damage.Canvas.ShowClose);
            manager.Update("damage", e => e with { Locked = false });
            foreach (var (module, style) in new[] { ("damage", ""), ("combo_skill", "circles"), ("combo_skill", "bars"),
                ("ultimate", ""), ("special_resource", ""), ("buff_duration", ""), ("uid_mask", "") })
            {
                manager.Update("damage", entry => entry with { SourceValue = module,
                    TemplateSettings = (EndfieldLogs.Core.Compatibility.EvidenceObject)EndfieldLogs.Core.Compatibility.EvidenceJson.Parse(
                        "{\"display_style\":\"" + style + "\"}") });
                var window = manager.Windows["damage"];
                if (module is not ("damage" or "uid_mask"))
                {
                    window.Canvas.Receive(HudSamples.Example(module, false));
                    if (module == "ultimate" || module == "buff_duration" && SystemParameters.ClientAreaAnimation)
                        CheckAnimation(window, module, Check);
                }
                var natural = window.Canvas.NaturalSize;
                bool Fitted() => ContentFills(new(window.Width, window.Height), natural);
                Check(module + style + "_initial_content_ratio", Fitted());
                window.Width *= .9; window.UpdateLayout();
                Check(module + style + "_width_resize_content_ratio", Fitted());
                window.Height *= 1.1; window.UpdateLayout();
                Check(module + style + "_height_resize_content_ratio", Fitted());
                foreach (var edge in Enumerable.Range(1, 8))
                {
                    var size = OverlayWindow.ConstrainSize(new(window.Width + 35, window.Height + 20),
                        new(window.Width, window.Height), natural, edge, 80, 36);
                    Check(module + style + "_edge_" + edge + "_content_ratio",
                        ContentFills(size, natural));
                }
                InputUntouched(module + style);
            }
            manager.Windows["damage"].Close();
            Check("close_to_hide_retains_capture_window_and_factories", manager.Windows["damage"].IsVisible
                && ReferenceEquals(resumed, Graphics(manager)) && resumed.Shapes.NativePointer != 0);
            manager.Dispose();
            Check("dispose_releases_recreated_factories", Graphics(manager) is null && manager.Windows.Count == 0
                && resumed.Shapes.NativePointer == 0 && resumed.Text.NativePointer == 0);
            CheckHudCycles(store, diagnostics, checks, Check, true);
            CheckHudCycles(store, diagnostics, checks, Check, false);
            CheckTargetCycles(checks);
            InputUntouched("disposed");
            Check("no_diagnostics", diagnostics.Count == 0);
            checks["passed"] = true; exit = 0;
        }
        catch (Exception error) { checks["error"] = error.ToString(); checks["passed"] = false; }
        finally
        {
            checks["scope"] = "Ownership and geometry; desktop alpha zero; no input, capture, forced GC or sustained benchmark.";
            checks["assembly_sha256"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(typeof(ProductApplication).Assembly.Location)));
            File.WriteAllText(output, JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            app.Shutdown(); temporary.Delete(true);
        }
        return exit;
    }

    private static void CheckHudCycles(SettingsStore store, List<string> messages,
        Dictionary<string, object?> results, Action<string, bool> check, bool retainDamage)
    {
        string[] modules = ["combo_skill", "ultimate", "special_resource", "buff_duration"];
        var entries = modules.Select(key => new OverlaySettings
            { Id = key, Enabled = true, Hidden = true, SourceValue = key }).ToArray();
        var keep = retainDamage ? new OverlaySettings[] { new() { Id = "damage", Enabled = true, Hidden = true } } : [];
        using var manager = new OverlayManager(store, messages.Add);
        using var process = Process.GetCurrentProcess();
        var samples = new List<object>();
        for (var i = 0; i <= 30; ++i)
        {
            store.Update(s => s with { Overlays = [.. keep, .. entries] });
            manager.Sync();
            var device = Graphics(manager)!;
            var handles = modules.Select(k => manager.Windows[k].Handle).ToArray();
            if (handles.Length != modules.Length || manager.Windows.Values.Any(w => w.DesktopVisible))
                throw new InvalidOperationException("Missing or visible verification window");
            foreach (var module in modules)
            {
                manager.Receive(HudSamples.Example(module, false, 2 * i + 1));
                manager.Receive(HudSamples.Example(module, true, 2 * i + 2));
            }
            // Dispose the last consumer during a pulse, then let already-queued callbacks drain.
            store.Update(s => s with { Overlays = keep });
            manager.Sync();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            bool expectedDevice = retainDamage ? ReferenceEquals(Graphics(manager), device) :
                Graphics(manager) == null && device.Shapes.NativePointer == 0 && device.Text.NativePointer == 0;
            if (handles.Any(IsWindow) || !expectedDevice || manager.Requirements.Count != keep.Length || manager.Feed.Hud.Any())
                throw new InvalidOperationException("Window or subscription retained in cycle " + i);
            if (i % 10 == 0)
            {
                samples.Add(Resources(process, i));
            }
        }
        var id = retainDamage ? "with_damage" : "all_closed";
        results[id + "_cycle_samples"] = samples;
        check(id + "_30_restarts_release_surfaces_and_subscriptions", samples.Count == 4);
    }

    private static object Resources(Process process, int cycle)
    {
        var types = VisionCaptureProbe.HandleTypes().GroupBy(k => k.Key.Split(':')[0])
            .ToDictionary(group => group.Key, group => group.Sum(pair => pair.Value));
        process.Refresh();
        return new { cycle, handles = process.HandleCount, gdi = GetGuiResources(process.Handle, 0),
            user = GetGuiResources(process.Handle, 1), bytes = process.PrivateMemorySize64, types };
    }

    // A constant, never-shown HWND isolates render-target creation from HWND, HUD and capture lifetimes.
    private static void CheckTargetCycles(Dictionary<string, object?> results)
    {
        using var process = Process.GetCurrentProcess();
        var window = new OverlayWindow(new() { SourceValue = "uid_mask", Hidden = true },
            NativeSkins.Builtin("uid_mask"), new AvatarCache(ProductApplication.ResolveRoot()), _ => { });
        try
        {
            foreach (var hardware in new[] { false, true })
            {
                var before = Resources(process, 0);
                var accelerated = 0;
                for (int i = 0; i < 10; ++i)
                {
                    using var target = new OverlayGraphics(window.Handle, preferHardware: hardware);
                    target.Render(window.Canvas, 180, 36, 1);
                    if (target.Hardware) accelerated++;
                }
                results[hardware ? "hardware_targets" : "software_targets"] =
                    new { before, after = Resources(process, 10), accelerated };
            }
        }
        finally { window.DisposeWindow(); }
    }

    private static void CheckInteraction(OverlayGraphicsDevice graphics, Action<string, bool> check)
    {
        // Never show an interactive HWND. Inspect its native styles without generating mouse messages.
        var hidden = false;
        var entry = new OverlaySettings { SourceValue = "ultimate", Hidden = false };
        var window = new OverlayWindow(entry, NativeSkins.Builtin("ultimate"), new AvatarCache(ProductApplication.ResolveRoot()),
            updated => hidden = updated.Hidden, graphics);
        try
        {
            bool Transparent() => ((long)WindowInterop.GetWindowLong(window.Handle, WindowInterop.ExtendedStyle) & WindowInterop.Transparent) != 0;
            check("unshown_interactive_styles", !window.IsVisible && !Transparent() && window.Canvas.ShowClose);
            var original = window.Canvas.NaturalSize;
            window.ApplyInteraction(false, false, true);
            check("global_hide_title_compacts_window", !window.Canvas.ShowClose && !window.Entry.HideTitleBar &&
                window.Canvas.NaturalSize.Height < original.Height && !window.Locked && !Transparent());
            window.ApplyInteraction(false, false);
            check("global_show_title_restores_layout", window.Canvas.ShowClose && window.Canvas.NaturalSize == original);
            window.ApplyInteraction(true, false);
            window.Close();
            check("locked_retains_hover_and_disables_close", !Transparent() && !hidden && !window.Canvas.ShowClose);
            window.ApplyInteraction(false, true);
            window.Close();
            check("pass_through_disables_close", Transparent() && !hidden && !window.Canvas.ShowClose);
            window.ApplyInteraction(false, false);
            window.Close();
            check("unlock_allows_close_to_hide", hidden && !window.DesktopVisible && Transparent());
        }
        finally { window.DisposeWindow(); }
    }

    private static void CheckAnimation(OverlayWindow window, string module, Action<string, bool> check)
    {
        static void Drain(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        var count = 0;
        window.RenderStageChanged = stage => { if (stage == OverlayWindow.RenderStage.Complete) count++; };
        try
        {
            bool slide = module == "buff_duration";
            window.Canvas.Receive(HudSamples.Example(module, true, 2));
            check(slide ? "buff_slide_on_hidden_surface" : "confirmed_pulse_on_hidden_obs_surface", window.Canvas.Animating);
            Drain(600);
            var completed = count;
            check(slide ? "buff_slide_ends_with_clean_surface" : "pulse_ends_with_clean_surface", completed >= 2 && !window.Canvas.Animating);
            window.Canvas.Receive(HudSamples.Example(module, true, 3));
            Drain(180);
            check(slide ? "idle_buff_stops_drawing" : "idle_surface_stops_drawing", completed == count);
        }
        finally { window.RenderStageChanged = null; }
    }
}
