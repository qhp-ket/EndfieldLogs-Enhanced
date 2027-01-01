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
    private readonly ComboBox source = new() { MinWidth = 148, Margin = new(5, 0, 0, 0) };
    private string? announced;
    internal event Action<string?>? VersionChanged;
    private readonly TextBlock status = Ui.Text("");
    private readonly Button check, install, local, cancel, download, ignore;
    private readonly TextBlock notes = Ui.Text("");
    private readonly ScrollViewer changelog = new() { MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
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
        WrapPanel heading = new() { Margin = new(0, 0, 0, 4) };
        var product = Ui.Text("Endfield Logs - Enhanced · " + Version);
        product.Margin = new(0, 0, 24, 8);
        product.VerticalAlignment = VerticalAlignment.Center;
        heading.Children.Add(product);
        var caption = Ui.Text("下载源");
        caption.VerticalAlignment = VerticalAlignment.Center;
        StackPanel selector = new() { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 8) };
        selector.Children.Add(caption);
        selector.Children.Add(source);
        heading.Children.Add(selector);
        Children.Add(heading);
        System.Windows.Automation.AutomationProperties.SetName(source, "更新下载源");
        source.ToolTip = "自动检测优先从 GitHub 检查版本，下载时比较官方源和镜像的实际速度。手动选择镜像时，失败后重试 GitHub。";
        const string automatic = "自动检测", official = "GitHub 官方";
        source.Items.Add(automatic);
        source.Items.Add(official);
        foreach (var mirror in UpdateDownload.Mirrors) source.Items.Add(mirror);
        string Selected() => UpdateDownload.NormalizeMirror(settings.Current.UpdateMirror) switch
        {
            UpdateDownload.Automatic => automatic,
            "" => official,
            var host => host
        };
        source.SelectedItem = Selected();
        source.SelectionChanged += (_, _) =>
        {
            var mirror = Equals(source.SelectedItem, automatic) ? UpdateDownload.Automatic :
                UpdateDownload.NormalizeMirror(source.SelectedItem as string ?? "");
            if (mirror == settings.Current.UpdateMirror) return;
            try { settings.Update(current => current with { UpdateMirror = mirror }); }
            catch (Exception error)
            {
                source.SelectedItem = Selected();
                notify("保存更新下载源失败：" + error.Message);
            }
        };
        WrapPanel actions = new();
        Children.Add(actions);
        status.Margin = new(0, 4, 0, 0);
        notes.Margin = new(0, 8, 0, 0);
        Ui.SpaceLines(notes);
        Ui.SpaceLines(status);
        Children.Add(status);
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
        changelog.Content = notes;
        Children.Add(changelog);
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
        status.Visibility = p.Phase.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (announced != Release?.Version)
        {
            announced = Release?.Version;
            VersionChanged?.Invoke(announced);
        }
        source.IsEnabled = !Busy;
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
        changelog.Visibility = notes.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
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
