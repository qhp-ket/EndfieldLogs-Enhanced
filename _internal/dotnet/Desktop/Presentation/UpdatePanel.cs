using System.Diagnostics;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Updates;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class UpdatePanel : StackPanel, IDisposable
{
    private readonly UpdateCoordinator coordinator;
    private readonly TextBlock status = Ui.Text("");
    private readonly Button check, install, local, cancel, download, ignore;
    private readonly TextBlock notes = Ui.Text("");
    private readonly ProgressBar progress = new() { Height = 7, Maximum = 1, Margin = new(4, 6, 4, 6) };

    internal string Status => status.Text;
    internal bool Busy => coordinator.Phase != UpdatePhase.Idle;
    internal ReleaseUpdate? Release => coordinator.Release;
    internal static string Version => UpdateCoordinator.Version;
    internal Task ScheduleAsync() => coordinator.ScheduleAsync();
    internal Task CheckAsync(bool manual) => coordinator.CheckAsync(manual);
    internal void Ignore() => coordinator.Ignore();
    internal void ResumeWhenIdle() => coordinator.ResumeWhenIdle();

    internal UpdatePanel(SettingsStore settings, Action<string> notify, Func<string, string, CancellationToken, Task<ReleaseUpdate?>>? query = null,
        Func<UpdateJob, Task>? installing = null, Func<bool>? occupied = null)
    {
        coordinator = new(settings, notify, query, installing, occupied);
        Children.Add(Ui.Text("Endfield Logs - Enhanced · " + Version));
        Children.Add(status);
        WrapPanel actions = new();
        Children.Add(actions);
        check = Ui.Button("检查更新", () => _ = CheckAsync(true));
        install = Ui.Button("一键更新", () => _ = coordinator.BeginAsync());
        local = Ui.Button("从本地安装…", SelectLocal);
        cancel = Ui.Button("取消下载", () =>
        {
            if (coordinator.Phase == UpdatePhase.Waiting) coordinator.InstallNextLaunch();
            else coordinator.Cancel();
        });
        download = Ui.Button("前往下载", () =>
        {
            if (Release is null) return;
            try { Process.Start(new ProcessStartInfo(Release.Url.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception error) { notify("打开发行页失败：" + error.Message); }
        });
        ignore = Ui.Button("忽略此版本", Ignore);
        foreach (var button in new[] { check, install, local, cancel, download, ignore }) actions.Children.Add(button);
        status.TextWrapping = notes.TextWrapping = TextWrapping.Wrap;
        Children.Add(progress);
        Children.Add(new ScrollViewer { Content = notes, MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        coordinator.Changed += Render;
        Render();
    }

    private void SelectLocal()
    {
        OpenFileDialog picker = new() { Title = "选择官方 ZIP，同目录需有对应的 .zip.update.json", Filter = "官方更新包|*.zip" };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) _ = coordinator.BeginAsync(picker.FileName);
    }

    private void Render()
    {
        var phase = coordinator.Phase;
        var p = coordinator.Status;
        status.Text = p.Phase;
        progress.Visibility = phase == UpdatePhase.Downloading ? Visibility.Visible : Visibility.Collapsed;
        progress.IsIndeterminate = phase == UpdatePhase.Downloading && p.Total == 0;
        if (p.Total > 0)
        {
            progress.Value = (double)p.Bytes / p.Total;
            status.Text += $"  {progress.Value:P0} · {p.Bytes / 1048576d:N2} / {p.Total / 1048576d:N2} MiB";
            return;
        }
        progress.Value = 0;
        notes.Text = Release?.Notes ?? "";
        download.Visibility = ignore.Visibility = Release == null ? Visibility.Collapsed : Visibility.Visible;
        check.IsEnabled = ignore.IsEnabled = !Busy;
        local.IsEnabled = !Busy && coordinator.Available;
        var waiting = phase is UpdatePhase.Waiting or UpdatePhase.Deferred;
        install.IsEnabled = waiting || (!Busy && coordinator.CanInstall);
        install.ToolTip = local.ToolTip = coordinator.Available ? "更新时会关闭程序并自动重启" : "仅支持带签名和独立更新器的便携安装";
        cancel.Visibility = waiting || phase == UpdatePhase.Downloading ? Visibility.Visible : Visibility.Collapsed;
        (install.Content, cancel.Content) = phase switch
        {
            UpdatePhase.Waiting => ("停止抓包并更新", "下次启动时安装"),
            UpdatePhase.Deferred => ("立即安装", "放弃更新"),
            _ => (coordinator.Retry ? "重试更新" : "一键更新", "取消下载")
        };
    }

    internal Task ShutdownAsync()
    {
        coordinator.Changed -= Render;
        return coordinator.ShutdownAsync();
    }

    public void Dispose()
    {
        coordinator.Changed -= Render;
        coordinator.Dispose();
    }
}
