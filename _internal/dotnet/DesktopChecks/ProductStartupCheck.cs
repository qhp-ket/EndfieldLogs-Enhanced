using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using EndfieldLogs.Core.Catalog;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Desktop.Verification;

/// <summary>Bounded nonactivating startup through ProductApplication, including its real service composition.</summary>
internal sealed class ProductStartupCheck : IDisposable
{
    private readonly string output;
    private readonly Dictionary<string, object?> result = [];
    private readonly DirectoryInfo temporary = Directory.CreateTempSubdirectory("endfield-startup-check-");
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly DispatcherTimer deadline = new() { Interval = TimeSpan.FromSeconds(20) };
    private MainWindow? window;
    internal string ProfileRoot => temporary.FullName;

    internal static int Run(string output, bool? mainFirst = null)
    {
        try
        {
            var root = ProductApplication.ResolveRoot();
            using var check = new ProductStartupCheck(output);
            SettingsCodec codec = new(new SettingsContext(check.ProfileRoot));
            IsolatedSettings.PrepareSettings(codec);
            SettingsStore settings = new(codec.Load(), codec);
            IsolatedSettings.ValidateSettings(settings.Current);
            var window = ProductApplication.CreateWindow(root, settings);
            check.Attach(window, settings, codec, mainFirst);
            Application.Current.Run(window);
            return check.Complete(window, root);
        }
        catch (Exception error) { WriteFailure(output, error); return 1; }
    }

    internal ProductStartupCheck(string output)
    {
        this.output = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.GetDirectoryName(this.output)!);
    }

    internal void Attach(MainWindow main, SettingsStore settings, SettingsCodec codec, bool? mainFirst = null)
    {
        window = main;
        BenchmarkWindow.Prepare(main);
        deadline.Tick += (_, _) =>
        {
            result["error"] = "产品启动或退出超过 20 秒";
            Application.Current.Shutdown(1);
        };
        deadline.Start();
        main.Loaded += async (_, _) =>
        {
            var posted = false;
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                BenchmarkWindow.Check();
                Check("real_main_window_loaded", main.IsLoaded && main.IsVisible && main.ActualWidth > 700);
                Check("shell_created_without_hotkey_bindings", main.Shell is { HotkeyCount: 0 });
                Check("jsonl_is_default", settings.Current.Service.TraceFormat == "jsonl");
                Check("initial_dark_theme", settings.Current.ThemeMode == "dark" && main.Background is SolidColorBrush brush && brush.Color.R < 100);
                foreach (var page in Enum.GetValues<MainPage>())
                {
                    main.Navigation.Select(page);
                    await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                    BenchmarkWindow.Check();
                    Check("navigation_" + page, main.Navigation.SelectedPage == page && main.Navigation.SelectedContent.IsVisible);
                    if (page == MainPage.Logs)
                        Check("runtime_log_visible_without_recording", main.Navigation.SelectedContent is TextBox log && log.Text.Contains("程序启动"));
                }
                main.Navigation.SetExpanded(false);
                Check("navigation_collapses", !main.Navigation.IsExpanded);
                main.Navigation.SetExpanded(true);
                settings.Update(current => current with { FontPercent = 150, ThemeMode = "light" }); main.ApplySettings();
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                Check("light_large_font", main.FontSize > 15 && main.Background is SolidColorBrush light && light.Color.R > 150);
                settings.Update(current => current with { FontPercent = 100, ThemeMode = "dark" }); main.ApplySettings();
                var restored = codec.Load();
                Check("configuration_saved_and_reloaded", restored.ThemeMode == "dark" && restored.FontPercent == 100
                    && restored.Service.TraceFormat == "jsonl" && !restored.StartCaptureOnLaunch && !restored.StartInputRecordingOnLaunch);
                Check("no_overlay_or_recording_autostart", main.Overlays.Windows.Count == 0 && !settings.Current.StartCaptureOnLaunch && !settings.Current.StartInputRecordingOnLaunch);
                result["ready_ms"] = watch.Elapsed.TotalMilliseconds;
                if (mainFirst != null)
                {
                    await PostCloseGroup(main, settings, mainFirst.Value);
                    posted = true;
                }
            }
            catch (Exception error) { result["error"] = error.ToString(); }
            finally { if (!posted) main.Close(); }
        };
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint handle, uint message, nint command, nint data);

    private async Task PostCloseGroup(MainWindow main, SettingsStore settings, bool mainFirst)
    {
        BattleAnalysisWindow Open()
        {
            var resources = new ResourceFiles(Path.Combine(ProductApplication.ResolveRoot(), "_internal"));
            BattleAnalysisWindow window = new(new EvidenceObject(new Dictionary<string, EvidenceValue>()), settings,
                resources: resources, placementAnchor: main);
            main.TrackAnalysis(window);
            BenchmarkWindow.Prepare(window);
            window.Show();
            return window;
        }
        static void Post(Window window)
        {
            if (!PostMessage(new WindowInteropHelper(window).Handle, 0x0112, 0xf060, 0))
                throw new InvalidOperationException("Failed to queue SC_CLOSE");
        }

        var first = Open();
        var other = Open();
        Post(other);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        BenchmarkWindow.Check();
        Check("single_timeline_close", main.IsVisible && first.IsVisible && !other.IsVisible && !main.ServicesDisposed);
        var replacement = Open();
        var timelinesClosed = 0;
        first.Closed += (_, _) => timelinesClosed++;
        replacement.Closed += (_, _) => timelinesClosed++;
        first.Closing += (_, _) => result["main_received_group_before_child_teardown"] = !main.IsEnabled;
        main.Closed += (_, _) => result["both_timelines_closed"] = timelinesClosed == 2;
        if (mainFirst) Post(main);
        Post(first);
        Post(replacement);
        if (!mainFirst) Post(main);
    }

    private void Check(string name, bool passed)
    {
        result[name] = passed;
        if (!passed) throw new InvalidOperationException(name);
    }

    internal int Complete(MainWindow main, string root)
    {
        deadline.Stop(); BenchmarkWindow.Check();
        Check("real_services_disposed_on_close", main.ServicesDisposed && !main.IsVisible);
        var runtimeLog = File.ReadAllText(Path.Combine(ProfileRoot, ".dev-gui", "logs", "runtime.log"));
        Check("runtime_log_flushed_on_close", runtimeLog.Contains("程序启动") && runtimeLog.Contains("程序退出"));
        result["passed"] = !result.ContainsKey("error") &&
            result.GetValueOrDefault("main_received_group_before_child_teardown") is not false &&
            result.GetValueOrDefault("both_timelines_closed") is not false;
        result["root"] = root;
        result["process_path"] = Environment.ProcessPath;
        result["runtime_path"] = typeof(object).Assembly.Location;
        result["wpf_path"] = typeof(Application).Assembly.Location;
        result["desktop_path"] = typeof(MainWindow).Assembly.Location;
        result["boundary"] = "Independent check host/common ProductApplication initialization, actual MainWindow and real inactive services, isolated configuration; nonactivating/input-transparent window. No capture, input worker, global hotkeys, release query, game or physical input.";
        result["elapsed_ms"] = watch.Elapsed.TotalMilliseconds;
        File.WriteAllText(output, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return (bool)result["passed"]! ? 0 : 1;
    }

    internal static void WriteFailure(string output, Exception error)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, JsonSerializer.Serialize(new { passed = false, error = error.ToString() }));
    }

    public void Dispose()
    {
        deadline.Stop();
        // The normal Closing path disposes the services. Keep the profile if an exceptional shutdown interrupted it.
        if (window is null || window.ServicesDisposed) temporary.Delete(true);
    }
}
