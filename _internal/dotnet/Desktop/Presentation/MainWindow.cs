using EndfieldLogs.Core.Resources;
using EndfieldLogs.Runtime.Vision;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Realtime;
using EndfieldLogs.Runtime.Services;
using EndfieldLogs.Desktop.Overlays;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class MainWindow : Window
{
    private readonly SettingsStore settings;
    private readonly ResourceFiles resources;
    private readonly CaptureController capture;
    private readonly IndependentServiceController independent;
    private readonly OverlayManager overlays;
    private readonly HistoryController history;
    private readonly HistoryPage historyPage;
    private readonly BattleSummaryView summary = new();
    private readonly TextBlock notice = Ui.Text("");
    internal HomePage Home { get; }
    private readonly TextBox diagnostic = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button captureButton, inputButton, newRecordingButton;
    internal MainNavigation Navigation { get; } = new();
    private readonly ConcurrentQueue<string> messages = new();
    private readonly DispatcherTimer timer;
    private readonly RuntimeLog runtimeLog;
    private string? lastServiceState;
    private EvidenceObject? liveSnapshot;
    private string? lastError, lastRecordingError;
    private UpdateHost? updateHost;
    private bool preparingUpdate;
    private readonly HashSet<Task> pendingTasks = [];
    private bool wasRunning, closing, cleaned, rotatingRecording;
    private HudModules remoteHud;
    private int visualQueued;
    private readonly List<BattleAnalysisWindow> analysisWindows = [];
    internal HistoryController History => history;
    internal BattleSummaryView Summary => summary;
    internal bool ServicesDisposed => cleaned;
    internal OverlayManager Overlays => overlays;
    internal MainWindow(SettingsStore settings, ResourceFiles resources, Func<SettingsStore, CaptureController>? captureFactory = null,
        Func<SettingsStore, Action<IReadOnlySet<string>>, Action<string>, IndependentServiceController>? independentFactory = null, UpdateBoot? update = null)
    {
        this.settings = settings; this.resources = resources;
        runtimeLog = new(Path.Combine(settings.Context.ApplicationRoot, ".dev-gui", "logs", "runtime.log"));
        updates = new(settings, Notify, installing: InstallAsync, occupied: () => ServicesBusy);
        if (update != null) ShowActivated = false;
        const string caption = "Endfield Logs - Enhanced";
        Title = caption;
        updates.VersionChanged += version =>
        {
            Title = version == null ? caption : $"{caption}  ·  发现新版 {version}，请前往设置更新";
            if (version != null) Log(updates.Status);
        };
        Width = 1200; Height = 800; MinWidth = 780; MinHeight = 500; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        capture = captureFactory?.Invoke(settings) ?? new(resources, settings);
        independent = independentFactory?.Invoke(settings, capture.SetStreams, QueueNotice) ?? ServiceComposition.Independent(settings, capture.SetStreams, QueueNotice);
        overlays = new(settings, QueueNotice);
        overlays.ReturnLiveRequested += ReturnLive;
        independent.VisualChanged += ScheduleVisual;
        overlays.RequirementsChanged += _ => { UpdateRequirements(); SyncAxisOverlay(); };
        var analyzer = new HistoryAnalyzer(resources, retainResourceEvidence: true);
        history = new(settings, new(Path.Combine(settings.Context.ApplicationRoot, ".dev-gui", "history-index"), resources: resources), analyzer, capture.IsWriting);
        historyPage = new(history, Track, Notify, ReturnLive, summary, () => settings.Current.Service.LogDirectory, settings);
        overlays.DamageSourceChanged += ApplyResourceSettings;
        historyPage.EndaxisRequested += OpenEndaxis;
        historyPage.SourceRenamed += (oldPath, newPath) =>
        {
            foreach (var window in analysisWindows.ToArray()) Track(window.RelocateInputAsync(oldPath, newPath));
            if (history.ReadSummarySnapshot() is { } report) { summary.SetSnapshot(report, historical: true); overlays.ShowHistory(report, history.Record?.Label ?? "已加载"); }
        };
        DockPanel root = new(); Content = root;
        notice.Padding = new(6); DockPanel.SetDock(notice, Dock.Bottom); root.Children.Add(notice);
        root.Children.Add(Navigation);
        Home = new(settings.Context.ApplicationRoot, () => Guard(ToggleCapture), () => Guard(independent.ToggleInput),
            () => Track(NewRecordingAsync()), HideGui, ShowInputSettings, () => Navigation.Select(MainPage.Overlays));
        captureButton = Home.CaptureButton; inputButton = Home.InputButton; newRecordingButton = Home.NewRecordingButton;
        Navigation.AddPage(MainPage.Home, "首页", "\uE80F", Home);
        Navigation.AddPage(MainPage.Overlays, "悬浮窗", "\uE737", new OverlaysPage(settings, overlays, Notify, ShowVisionSettings), newGroup: true);
        Navigation.AddPage(MainPage.History, "战斗日志", "\uE81C", historyPage);
        Navigation.AddPage(MainPage.Logs, "运行日志", "\uE8A5", diagnostic, newGroup: true);
        var settingsPage = new SettingsPage(settings, ApplySettings, Notify, updates, active =>
        {
            shell?.SuspendHotkeys(active);
            if (!active) shell?.Configure(settings.Current.ToggleGuiHotkey, settings.Current.ToggleOverlaysHotkey, settings.Current.ToggleRecordingHotkey);
        }, ApplyResourceSettings);
        Navigation.AddPage(MainPage.Settings, "设置", "\uE713", settingsPage);
        Log($"程序启动，版本 {UpdateCoordinator.Version}，PID {Environment.ProcessId}；运行日志：{runtimeLog.Path}");
        if (runtimeLog.Error is { } logError) notice.Text = "运行日志无法写入：" + logError;
        Navigation.PageChanged += key => { if (key == MainPage.History) Track(history.RefreshAsync()); };
        ApplySettings();
        InitializeShell();
        capture.DispatchSummaries(new DispatcherSynchronizationContext(Dispatcher, DispatcherPriority.Render), PresentSummary);
        independent.SetRequirements(["analysis_summary"]);
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Poll(), Dispatcher);
        Loaded += (_, _) =>
        {
            if (update != null)
            {
                try { update.Confirm(this); }
                catch (Exception error) { Log("更新启动失败", error); Close(); return; }
            }
            if (UpdateHost.StartupNotice is { } notice) Notify(notice);
            Track(history.RefreshAsync());
            overlays.Sync();
            if (settings.Current.OverlayMigrationCount > 0) Notify($"已迁移悬浮窗配置，移除 {settings.Current.OverlayMigrationCount} 个旧格式条目，可按需导入自定义皮肤。");
            if (update == null && settings.Current.StartCaptureOnLaunch) Guard(capture.Start);
            if (settings.Current.CheckUpdatesOnStart) Track(updates.ScheduleAsync());
        };
        Closing += OnClosing;
    }
    internal void Notify(string text)
    { notice.Text = text; Log(text); }
    private void Log(string text, Exception? error = null)
    { diagnostic.AppendText(runtimeLog.Write(text, error) + "\n"); if (diagnostic.Text.Length > 64 * 1024) diagnostic.Text = diagnostic.Text[^48_000..]; diagnostic.ScrollToEnd(); }
    private void QueueNotice(string text) => messages.Enqueue(text);
    private void Guard(Action action) { try { action(); } catch (Exception error) { notice.Text = error.Message; Log("操作失败", error); } }
    private bool ServicesBusy => capture.Running || rotatingRecording || independent.InputBusy || axisWindow?.Busy == true;
    private async Task InstallAsync(EndfieldLogs.Runtime.Updates.UpdateJob job)
    {
        if (closing || rotatingRecording) throw new InvalidOperationException("请等记录状态切换完成后重试");
        IsEnabled = false;
        preparingUpdate = true;
        UpdateHost? host = null;
        try
        {
            host = await Task.Run(() => UpdateHost.Start(job));
            if (closing) throw new OperationCanceledException();
            if (capture.Running)
            {
                await capture.StopAsync();
                if (capture.Poll().Error is { Length: > 0 } failure) throw new IOException(failure);
            }
            await independent.StopInputForUpdateAsync();
            if (closing) throw new OperationCanceledException();
            updateHost = host;
            host = null;
            Close();
        }
        finally
        {
            host?.Dispose();
            preparingUpdate = false;
            if (!closing) IsEnabled = true;
        }
    }
    internal void Track(Task task)
    {
        pendingTasks.Add(task);
        _ = ObserveAsync(task);
    }
    private async Task ObserveAsync(Task task)
    { try { await task; } catch (OperationCanceledException) when (closing) { } catch (Exception error) { runtimeLog.Write("后台操作失败", error); if (!closing) QueueNotice(error.Message); } finally { pendingTasks.Remove(task); } }
    private void ToggleCapture()
    { if (capture.Running) Track(capture.StopAsync()); else { liveSnapshot = null; overlays.ClearLive(); if (history.DisplayedKey is null) summary.SetSnapshot(null); capture.Start(); } }
    private async Task NewRecordingAsync()
    {
        if (rotatingRecording || preparingUpdate || closing || !capture.Running || capture.Poll().Status?.Running != true) return;
        rotatingRecording = true; newRecordingButton.IsEnabled = false;
        try
        {
            var active = !capture.Poll().Recording;
            var paths = await capture.SetRecordingAsync(active);
            if (closing) return;
            await independent.SetRecording(active, paths?.TracePath);
            overlays.SetRecording(active);
            Notify(active ? "已开始记录：" + Path.GetFileName(paths!.TracePath) : "已停止记录，抓包与实时分析继续运行。");
            Track(history.RefreshAsync());
        }
        finally { rotatingRecording = false; }
    }
    private void UpdateRequirements()
    {
        overlays.KeepRemote(remoteHud);
        independent.SetRequirements(overlays.Requirements.Concat(["analysis_summary"]).Concat(HudStreams.Names(remoteHud)));
        capture.RequestHud(HudStreams.Requested(overlays.Requirements) | remoteHud |
            (visionSettings is null ? HudModules.None : HudModules.Ultimate));
        ApplyResourceSettings();
    }

    private void PresentSummary(LiveSnapshotFrame frame)
    {
        if (closing || preparingUpdate) return;
        try
        {
            liveSnapshot = frame.Snapshot;
            overlays.Receive(frame.ToEvidence());
            if (history.DisplayedKey is null) summary.SetSnapshot(liveSnapshot);
        }
        catch (Exception error) { Log("实时简报刷新失败", error); }
    }

    // At most one queued UI operation. Read the latest state when the dispatcher is ready.
    private void ScheduleVisual()
    {
        if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref visualQueued, 1) != 0) return;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            Interlocked.Exchange(ref visualQueued, 0);
            if (closing || preparingUpdate) return;
            try { PresentVisual(independent.TakeCombo()); }
            catch (Exception error) { Log("视觉浮窗刷新失败 " + error.Message); }
        }));
    }
    private void PresentVisual(EvidenceObject? combo)
    {
        if (combo is not null) { overlays.Receive(combo); capture.PublishHud(combo); }
        foreach (var message in independent.TakeHud()) { overlays.Receive(message); capture.PublishHud(message); }
    }
    internal void ReturnLive()
    { historyPage.AxisOverlay = false; history.ReturnLive(); summary.SetSnapshot(liveSnapshot); overlays.ReturnLive(); historyPage.UpdateState(); SyncAxisOverlay(); }
    private void ApplyResourceSettings()
    {
        var views = HudStreams.Demand(overlays.Requirements.Contains);
        capture.ApplyResourceAttribution(overlays.Feed.Historical ? AttributionViews.Ordinary : views);
        var update = history.SetResourceDemand(views == AttributionViews.Ordinary ? null :
            settings.Current.Service.ResourceWeights with { Views = views });
        if (!update.IsCompletedSuccessfully) { Track(update); historyPage.UpdateState(); }
    }

    internal void ApplySettings()
    {
        ApplyResourceSettings();
        Ui.ApplyAppearance(this, settings.Current.ThemeMode, settings.Current.FontPercent);
        foreach (var window in analysisWindows) window.ApplyAppearance();
        if (axisWindow != null) Ui.ApplyAppearance(axisWindow, settings.Current.ThemeMode, settings.Current.FontPercent);
        if (visionSettings != null) Ui.ApplyAppearance(visionSettings, settings.Current.ThemeMode, settings.Current.FontPercent);
        shell?.Configure(settings.Current.ToggleGuiHotkey, settings.Current.ToggleOverlaysHotkey, settings.Current.ToggleRecordingHotkey);
        independent.RefreshGameExecutable();
        independent.ApplyInputPreference();
    }
    internal void Poll()
    {
        if (closing || preparingUpdate) return;
        try
        {
            while (messages.TryDequeue(out var message)) Notify(message);
            var state = capture.Poll();
            var requested = state.Running ? capture.RemoteHud : HudModules.None;
            if (remoteHud != requested)
            {
                remoteHud = requested; UpdateRequirements();
                // A local overlay may already have a stable reading when a remote client first subscribes.
                foreach (var cached in overlays.Feed.Hud) capture.PublishHud(cached);
            }
            foreach (var line in state.Diagnostics) Log(line);
            if (state.Error is { Length: > 0 } error && error != lastError) Notify("抓包故障：" + error);
            lastError = state.Error;
            if (state.RecordingError is { } failure && failure != lastRecordingError) Notify(failure);
            lastRecordingError = state.RecordingError;
            captureButton.Content = state.Stopping ? "正在停止…" : state.Running ? "停止抓包" : "启动抓包"; captureButton.IsEnabled = !state.Stopping;
            newRecordingButton.Content = state.Recording ? "停止记录" : "开始记录";
            newRecordingButton.IsEnabled = !rotatingRecording && state.Running && !state.Stopping && state.Status?.Running == true;
            Home.RecordingStatus.Text = state.Recording ? "记录中" : "未记录";
            overlays.SetRecording(state.Recording);
            Home.CaptureHint.Text = !state.Running ? state.Error is null ? "已停止" : "已停止：" + state.Error
                : state.Status is { } status ? $"抓包：{status.Flow.State}  ·  已收 {status.PacketsSeen:N0} 包  ·  丢弃 {status.QueueDrops:N0}" : "正在启动抓包…";
            Home.UpdateCapture(state);
            if (state.Running)
            {
                overlays.Feed.SetMembers(state.Members);
                independent.SetSession(state.Status?.Flow.SessionId);
                independent.SetMembers(state.Members);
                independent.Calibrate(capture);
                _ = independent.SetRecording(state.Recording, state.TracePath);
            }
            else if (wasRunning)
            {
                independent.CaptureStopped(); Track(history.RefreshAsync());
                liveSnapshot = null; overlays.ClearLive(); if (history.DisplayedKey is null) summary.SetSnapshot(null);
            }
            wasRunning = state.Running;
            var services = independent.Poll();
            visionSettings?.Refresh();
            PresentVisual(services.ComboSnapshot);
            foreach (var message in capture.TakeTimers(independent.ActiveBattleId)) { overlays.Receive(message); capture.PublishHud(message); }
            inputButton.Content = independent.InputEnabled ? "禁用输入记录" : "启用输入记录";
            Home.UpdateInput(services.InputStatus);
            if (independent.InputEnabled && !services.InputRunning && services.InputStatus.Get("status") is not EvidenceText { Value: "error" }) Home.InputStatus.Text = "已启用 · 等待开始记录伤害日志";
            Home.VisionStatus.Text = services.VisualStatus;
            var inputState = services.InputStatus.Get("status") is EvidenceText inputStatus ? inputStatus.Value : "未知";
            var serviceState = $"抓包 {(state.Running ? state.Status?.Flow.State.ToString() ?? "正在启动" : "已停止")}；记录 {(state.Recording ? "记录中" : "未记录")}；输入 {inputState}；图像识别 {services.VisualStatus}";
            if (serviceState != lastServiceState) { Log(serviceState); lastServiceState = serviceState; }
            var notifications = history.Drain();
            var follow = history.FollowRecordingAsync(state.Recording ? capture.CompletedBattle : null);
            if (!follow.IsCompletedSuccessfully) Track(follow);
            foreach (var update in notifications)
            {
                foreach (var errorText in update.Errors) Notify(errorText);
                if (update.Kind == "analysis" && history.ReadSummarySnapshot() is { } snapshot)
                { historyPage.AxisOverlay = false; SyncAxisOverlay(); summary.SetSnapshot(snapshot, historical: true); overlays.ShowHistory(snapshot, history.Record?.Label ?? "已加载"); }
                if (update.OpenDetails && history.ReadOnlySnapshot(update.ResourceDetails, update.SupportDetails, update.SelfDetails) is { } report)
                {
                    ShowAnalysis(report, history.Record);
                }
            }
            if (notifications.Count > 0) historyPage.RefreshRows();
            else historyPage.RefreshActivity();
            updates.ResumeWhenIdle();
        }
        catch (Exception error) { if (error.Message != lastError) { notice.Text = error.Message; Log("界面状态更新失败", error); } lastError = error.Message; }
    }
    private async void OnClosing(object? sender, CancelEventArgs args)
    {
        if (cleaned) return;
        args.Cancel = true; if (closing) return; closing = true; timer.Stop(); IsEnabled = false;
        closeRequests.Clear();
        try
        {
            shell?.Dispose();
            var updateCleanup = updates.ShutdownAsync();
            independent.VisualChanged -= ScheduleVisual;
            visionSettings?.Close();
            axisWindow?.Close();
            foreach (var window in analysisWindows.ToArray()) window.Close();
            history.Dispose();
            overlays.Dispose();
            await Task.WhenAll(updateCleanup, independent.DisposeAsync().AsTask(), capture.DisposeAsync().AsTask());
            if (updateHost != null)
            {
                foreach (var task in pendingTasks.ToArray())
                    try { await task; } catch (OperationCanceledException) { }
                updateHost.Accept();
            }
        }
        catch (Exception error)
        {
            Log("退出清理失败", error);
            if (updateHost != null) Environment.ExitCode = 1;
        }
        // Cleanup may complete synchronously. Defer the second close until WPF leaves the first Closing event.
        finally { updateHost?.Dispose(); Log("程序退出，服务清理流程结束"); runtimeLog.Dispose(); cleaned = true; _ = Dispatcher.BeginInvoke(new Action(Close)); }
    }
}
