using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using EndfieldLogs.Desktop.Windows;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class MainWindow
{
    private ShellIntegration? shell;
    private readonly UpdatePanel updates;
    private readonly List<(WeakReference<Window> Window, WindowState State)> hiddenWindows = [];
    internal ShellIntegration? Shell => shell;
    private void InitializeShell()
    {
        SourceInitialized += (_, _) =>
        {
            ComponentDispatcher.ThreadFilterMessage += FilterClose;
            Closed += (_, _) => ComponentDispatcher.ThreadFilterMessage -= FilterClose;
            shell = new(this, RestoreGui, HideGui, ToggleGui, overlays.ToggleVisible, Notify, () => Track(NewRecordingAsync()));
            shell.Configure(settings.Current.ToggleGuiHotkey, settings.Current.ToggleOverlaysHotkey, settings.Current.ToggleRecordingHotkey);
        };
    }
    // Explorer posts one command per top-level HWND. Leave those windows
    // intact until the dispatcher has drained the group of native messages.
    private readonly HashSet<Window> closeRequests = [];
    private void FilterClose(ref MSG message, ref bool handled)
    {
        const int close = 0x0010, systemCommand = 0x0112, systemClose = 0xf060;
        if (handled || closing || !(message.message == close ||
            message.message == systemCommand && ((long)message.wParam & 0xfff0) == systemClose)) return;
        if (HwndSource.FromHwnd(message.hwnd)?.RootVisual is not Window target ||
            target != this && !(target is BattleAnalysisWindow timeline && analysisWindows.Contains(timeline))) return;
        handled = true;
        if (closeRequests.Add(target) && closeRequests.Count == 1)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(DrainCloseRequests));
    }

    private void DrainCloseRequests()
    {
        if (closing) return;
        var all = closeRequests.Contains(this);
        var requested = closeRequests.ToArray();
        closeRequests.Clear();
        if (all) Close();
        else foreach (var window in requested.OfType<BattleAnalysisWindow>())
            if (analysisWindows.Contains(window)) window.Close();
    }

    private bool Belongs(Window window)
    {
        for (Window? candidate = window; candidate is not null; candidate = candidate.Owner)
            if (candidate == this || candidate is BattleAnalysisWindow analysis && analysisWindows.Contains(analysis))
                return true;
        return false;
    }
    internal void ToggleGui()
    {
        if (closing) return;
        if (Application.Current.Windows.OfType<Window>().Any(window => Belongs(window) && window.IsVisible && window.WindowState != WindowState.Minimized)) HideGui(); else RestoreGui();
    }
    internal void HideGui()
    {
        if (closing) return;
        foreach (var window in Application.Current.Windows.OfType<Window>().Where(window => window != this && Belongs(window) && window.IsVisible).ToArray())
        { hiddenWindows.Add((new(window), window.WindowState)); window.Hide(); }
        history.ReleaseDetails();
        if (shell?.TrayAvailable == true) Hide(); else WindowState = WindowState.Minimized;
    }
    internal void RestoreGui()
    {
        if (closing) return; Show(); WindowState = WindowState.Normal;
        var restore = hiddenWindows.ToArray(); hiddenWindows.Clear();
        foreach (var entry in restore) if (entry.Window.TryGetTarget(out var window) && window.IsLoaded)
        { window.WindowState = entry.State; window.Show(); }
        Activate(); Poll();
    }
}
