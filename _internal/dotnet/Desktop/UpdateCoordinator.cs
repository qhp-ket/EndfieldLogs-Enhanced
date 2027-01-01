using System.IO;
using EndfieldLogs.Runtime;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Updates;

namespace EndfieldLogs.Desktop;

internal enum UpdatePhase { Idle, Checking, Downloading, Waiting, Deferred, Installing }

/// <summary>Owned by the UI thread. File operations and the update process run off-thread.</summary>
internal sealed class UpdateCoordinator : IDisposable
{
    private readonly SettingsStore settings;
    private readonly Action<string> notify;
    private readonly Func<string, string, CancellationToken, Task<ReleaseUpdate?>> query;
    private readonly Func<UpdateJob, Task>? install;
    private readonly Func<bool>? occupied;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? transfer;
    private UpdateJob? pending;
    private Task operation = Task.CompletedTask;
    private Task cleanup = Task.CompletedTask;
    private string? retryPath;
    private bool disposed;
    private string? Root => UpdateFiles.Configured && install != null && UpdateHost.Installation is { } path &&
        string.Equals(path, settings.Context.ApplicationRoot, StringComparison.OrdinalIgnoreCase) &&
        File.Exists(Path.Combine(path, UpdateFiles.Helper)) && File.Exists(Path.Combine(path, UpdateFiles.Manifest)) ? path : null;

    internal static string Version => ProductBuild.Version;
    internal event Action? Changed;
    internal UpdatePhase Phase { get; private set; }
    internal ReleaseUpdate? Release { get; private set; }
    internal bool Retry { get; private set; }
    internal bool Available => Root != null;
    internal bool CanInstall => Available && (Release?.Options.Length > 0 || retryPath != null);
    internal DownloadStatus Status { get; private set; } = new("");

    internal UpdateCoordinator(SettingsStore settings, Action<string> notify,
        Func<string, string, CancellationToken, Task<ReleaseUpdate?>>? query,
        Func<UpdateJob, Task>? install, Func<bool>? occupied)
    {
        this.settings = settings;
        this.notify = notify;
        this.query = query ?? ((current, ignored, token) => ReleaseUpdates.CheckAsync(current, ignored, token, mirror: settings.Current.UpdateMirror));
        this.install = install;
        this.occupied = occupied;
    }

    private void Show(UpdatePhase phase, string text)
    {
        Phase = phase;
        Status = new(text);
        if (!disposed) Changed?.Invoke();
    }

    internal async Task ScheduleAsync()
    {
        try
        {
            await Task.Delay(1200, lifetime.Token);
            if (settings.Current.CheckUpdatesOnStart) await CheckAsync(false);
        }
        catch (OperationCanceledException) when (disposed) { }
    }

    internal async Task CheckAsync(bool manual)
    {
        if (disposed || Phase != UpdatePhase.Idle) return;
        var before = Status.Phase;
        Show(UpdatePhase.Checking, manual ? "正在检查更新…" : before);
        try
        {
            var result = await query(Version, settings.Current.IgnoredUpdateVersion, lifetime.Token);
            if (disposed) return;
            if (result?.Version == settings.Current.IgnoredUpdateVersion.TrimStart('v')) result = null;
            SetRelease(result);
        }
        catch (Exception error)
        {
            if (!disposed) Show(UpdatePhase.Idle, manual ? "检查失败：" + Summary(error) : before);
        }
    }

    private static string Summary(Exception error)
    {
        var line = error.Message.Split('\n')[0];
        return line[..Math.Min(line.Length, 160)];
    }

    private void SetRelease(ReleaseUpdate? value)
    {
        Retry = false;
        retryPath = null;
        Release = value;
        var text = value == null ? "未检测到新版" : $"发现新版 {value.Version} · 发布日期 {value.PublishedAt.LocalDateTime:yyyy-MM-dd}";
        if (Available && value?.Options.FirstOrDefault() is { } choice)
            text += $" · {(choice.Delta ? "差量包" : "完整包")} {choice.Package.Size / 1048576d:N2} MiB";
        else if (value != null) text += " · 请前往发布页手动下载";
        Show(UpdatePhase.Idle, text);
    }

    internal void Ignore()
    {
        if (Release == null || disposed || Phase != UpdatePhase.Idle) return;
        try { settings.Update(current => current with { IgnoredUpdateVersion = Release.Version }); SetRelease(null); }
        catch (Exception error) { notify("保存忽略版本失败：" + Summary(error)); }
    }

    internal Task BeginAsync(string? local = null)
    {
        if (disposed || !operation.IsCompleted) return Task.CompletedTask;
        if (pending != null)
        {
            if (Phase == UpdatePhase.Deferred && !Unschedule(pending)) return Task.CompletedTask;
            return operation = FinishAsync();
        }
        if (Phase != UpdatePhase.Idle || Root is not { } root) return Task.CompletedTask;
        return operation = PrepareAsync(root, local);
    }

    private async Task PrepareAsync(string root, string? local)
    {
        Retry = false;
        retryPath = local ?? retryPath;
        var path = retryPath;
        var release = Release;
        var mirror = settings.Current.UpdateMirror;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        transfer = source;
        Show(UpdatePhase.Downloading, "正在准备更新…");
        var reporter = new Progress<DownloadStatus>(p =>
        {
            if (disposed || source != transfer) return;
            Status = p;
            Changed?.Invoke();
        });
        try
        {
            var result = await Task.Run(() => UpdateDownload.PrepareAsync(root, Version, release, path, reporter, source.Token, mirror));
            if (disposed || source.IsCancellationRequested)
            {
                await CleanupAsync(result);
                throw new OperationCanceledException();
            }
            pending = result;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { Reset(); }
        catch (Exception error) { Failed(error); }
        finally { transfer = null; }
        if (pending == null || disposed) return;
        if (occupied?.Invoke() == true) Show(UpdatePhase.Waiting, "已准备好，等待抓包和输入记录结束后安装。");
        else await FinishAsync();
    }

    internal void ResumeWhenIdle()
    {
        if (Phase == UpdatePhase.Waiting && !disposed && occupied?.Invoke() != true) operation = FinishAsync();
    }

    private async Task FinishAsync()
    {
        if (pending is not { } job || disposed) return;
        pending = null;
        Show(UpdatePhase.Installing, "正在启动更新器，完成后自动重启…");
        try { await install!(job); }
        catch (Exception error) { Failed(error); await CleanupAsync(job); }
    }

    private void Failed(Exception error)
    {
        Retry = true;
        Show(UpdatePhase.Idle, "更新失败：" + (error is OperationCanceledException ? "下载超时" : Summary(error)));
    }

    private void Reset()
    {
        retryPath = null;
        Retry = false;
        Show(UpdatePhase.Idle, "已取消更新");
    }

    internal void InstallNextLaunch()
    {
        if (disposed || Phase != UpdatePhase.Waiting || pending is not { } job) return;
        try { job.Schedule(); }
        catch (Exception error)
        {
            Cancel();
            notify("保存待安装更新失败，已取消安装：" + Summary(error));
            return;
        }
        Show(UpdatePhase.Deferred, "更新已保存，下次启动时自动安装。");
    }

    internal void Cancel()
    {
        transfer?.Cancel();
        if (pending is not { } job) return;
        if (Phase == UpdatePhase.Deferred && (disposed || !Unschedule(job))) return;
        pending = null;
        cleanup = Task.WhenAll(cleanup, CleanupAsync(job));
        Reset();
    }

    private bool Unschedule(UpdateJob job)
    {
        try { job.Unschedule(); return true; }
        catch (Exception error) { notify("取消待安装更新失败：" + Summary(error)); return false; }
    }

    internal Task ShutdownAsync()
    {
        Dispose();
        return Task.WhenAll(operation, cleanup);
    }

    private async Task CleanupAsync(UpdateJob job)
    {
        for (var i = 0; i < 10; i++)
        {
            try { await Task.Run(job.Clean); return; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (i == 9 && !disposed) notify("请在退出后清理未安装的更新：" + job.Folder);
                await Task.Delay(300);
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Cancel();
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
