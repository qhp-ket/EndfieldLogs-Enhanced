using System.Runtime.InteropServices;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Desktop.Windows;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Updates;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);

    private static async Task VerifyAnalysisWindows(MainWindow main, BattleAnalysisWindow analysis,
        HistoryRecord[] records, Action<string, bool> check)
    {
        const uint owner = 4; // GW_OWNER
        bool Independent(Window w) => w.Owner == null && w.ShowInTaskbar &&
            GetWindow(new WindowInteropHelper(w).Handle, owner) == 0;
        bool CanUseMain() => main.IsVisible && main.IsEnabled && IsWindowEnabled(new WindowInteropHelper(main).Handle);
        check("analysis_independent_taskbar_entry", Independent(analysis) && CanUseMain() &&
            analysis.Title.Contains(new HistoryRow(records[^1]).Started, StringComparison.Ordinal));
        main.WindowState = WindowState.Minimized;
        check("analysis_survives_main_minimize", analysis.IsVisible && analysis.WindowState == WindowState.Normal);
        main.WindowState = WindowState.Normal;
        analysis.WindowState = WindowState.Minimized;
        check("main_survives_analysis_minimize", CanUseMain() && main.WindowState == WindowState.Normal);

        await main.History.LoadAsync([records[0].Key], openDetails: true);
        main.Poll();
        var other = Application.Current.Windows.OfType<BattleAnalysisWindow>().Single(w => w != analysis);
        check("second_analysis_independent", Independent(other) && other.Title != analysis.Title &&
            other.WindowState == WindowState.Normal && analysis.WindowState == WindowState.Minimized && CanUseMain());
        main.HideGui();
        check("tray_hides_both_analyses", !other.IsVisible && !analysis.IsVisible);
        main.RestoreGui();
        check("tray_restores_individual_states", other.IsVisible && other.WindowState == WindowState.Normal &&
            analysis.IsVisible && analysis.WindowState == WindowState.Minimized);
        other.Close();
        analysis.WindowState = WindowState.Normal;
        check("closing_one_analysis_keeps_other_windows", CanUseMain() && analysis.IsVisible && !other.IsVisible);
        await main.History.LoadAsync([records[^1].Key]);
        main.Poll();
    }

    private static async Task VerifyShell(MainWindow window, BattleAnalysisWindow analysis, SettingsStore settings, Recorder recorder, Action<string, bool> check)
    {
        var shell = window.Shell ?? throw new InvalidOperationException("Missing shell adapter"); check("shell_adapter_initialized", window.Shell is not null);
        check("portable_hotkeys_parse_supported_keys", ShellIntegration.Parse("Ctrl+Shift+O") == (6u, 0x4Fu) && ShellIntegration.Parse("Meta+F24") == (8u, 0x87u)
            && ShellIntegration.Parse("Ctrl+-") == (2u, 0xBDu) && ShellIntegration.Parse("Ctrl+Shift") is null && ShellIntegration.Parse("bad+O") is null);
        var current = settings.Current;
        check("native_hotkeys_registered_on_owned_window", shell.HotkeyCount == 3);
        shell.SuspendHotkeys(true);
        shell.Configure(current.ToggleGuiHotkey, current.ToggleOverlaysHotkey, current.ToggleRecordingHotkey);
        check("editing_hotkeys_suspends_all_three_registrations", shell.HotkeyCount == 0);
        shell.SuspendHotkeys(false);
        shell.Configure(current.ToggleGuiHotkey, current.ToggleOverlaysHotkey, current.ToggleRecordingHotkey);
        check("leaving_hotkey_editor_restores_all_three_registrations", shell.HotkeyCount == 3);
        shell.Configure("bad+O", current.ToggleOverlaysHotkey, current.ToggleRecordingHotkey);
        check("invalid_hotkey_preserves_working_registration", shell.HotkeyCount == 3);
        SendMessage(new WindowInteropHelper(window).Handle, 0x0312, 0xB101, 0);
        check("native_hotkey_hides_independent_analysis_and_keeps_services", !analysis.IsVisible && (!window.IsVisible || window.WindowState == WindowState.Minimized) && recorder.Running && !window.ServicesDisposed);
        SendMessage(new WindowInteropHelper(window).Handle, 0x0312, 0xB101, 0);
        check("native_hotkey_restores_independent_analysis", window.IsVisible && window.WindowState == WindowState.Normal && analysis.IsVisible);
        window.HideGui(); SendMessage(new WindowInteropHelper(window).Handle, 0x8000 + 63, 1, 0x0202);
        check("tray_callback_restores_owned_gui", window.IsVisible && window.WindowState == WindowState.Normal && analysis.IsVisible);
        var oldIgnored = settings.Current.IgnoredUpdateVersion;
        TaskCompletionSource<ReleaseUpdate?> query = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using UpdatePanel panel = new(settings, _ => { }, (_, _, _) => query.Task);
        string? announcement = null;
        panel.VersionChanged += version => announcement = version;
        var pending = panel.CheckAsync(true);
        check("manual_update_disables_duplicate_requests", panel.Busy && panel.Status == "正在检查更新…");
        var release = new ReleaseUpdate("999.0.0", DateTimeOffset.Parse("2026-10-28T10:20:30Z", System.Globalization.CultureInfo.InvariantCulture), new("https://github.com/qhp-ket/EndfieldLogs-Enhanced/releases/tag/v999.0.0"));
        query.SetResult(release); await pending;
        check("update_result_reaches_native_about_panel", !panel.Busy && announcement == "999.0.0" && panel.Release?.Version == "999.0.0" && panel.Status.Contains("2026-10-28", StringComparison.Ordinal)
            && panel.Children.OfType<WrapPanel>().SelectMany(row => row.Children.OfType<Button>()).Count(button => button.Visibility == Visibility.Visible) == 5
            && panel.Children.OfType<WrapPanel>().SelectMany(row => row.Children.OfType<Button>()).ElementAt(1).Content?.ToString() == "一键更新");
        panel.Ignore(); check("ignore_update_persists_existing_config_field", settings.Current.IgnoredUpdateVersion == "999.0.0" && panel.Release is null && announcement is null);
        settings.Update(current => current with { IgnoredUpdateVersion = oldIgnored });
        TaskCompletionSource<ReleaseUpdate?> late = new(TaskCreationOptions.RunContinuationsAsynchronously);
        UpdatePanel closed = new(settings, _ => throw new InvalidOperationException("Late update notification"), (_, _, _) => late.Task);
        var lateRequest = closed.CheckAsync(true); closed.Dispose(); late.SetResult(release); await lateRequest;
        check("closed_update_panel_rejects_late_response", closed.Release is null);
        using UpdatePanel failed = new(settings, _ => { }, (_, _, _) => Task.FromException<ReleaseUpdate?>(new HttpRequestException("测试网络错误")));
        await failed.CheckAsync(true); check("manual_update_failure_is_recoverable", !failed.Busy && failed.Status.Contains("测试网络错误", StringComparison.Ordinal));
    }
}
