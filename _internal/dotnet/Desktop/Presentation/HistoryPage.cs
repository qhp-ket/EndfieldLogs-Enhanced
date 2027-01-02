using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Configuration;
using Microsoft.Win32;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed record HistoryRow(HistoryRecord Record)
{
    public string Name => Record.DungeonName is null or "" or DungeonCatalog.UnknownName or "未知" ? Started : Record.DungeonName;
    public string Title => Players.Length == 0 ? Name : $"{Name} · {Players}";
    public string Started => DateTimeOffset.FromUnixTimeMilliseconds(Record.StartedAtMs).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string Players { get; } = string.Join("、", Record.SquadNames.Count > 0
        ? Record.SquadNames : Record.Players.OrderBy(player => player.SquadIndex).Take(4).Select(player => player.DisplayName));
    public double? Damage => Record.AnalysisLoaded || !Record.IsTrace ? Record.TotalDamage : null;
    public double? Dps => Record.AnalysisLoaded || !Record.IsTrace ? Record.Dps : null;
    public double? Duration => Record.DurationMs > 0 ? Record.DurationMs / 1000d : null;
    public string Description => Record.AnalysisLoaded || !Record.IsTrace ? $"伤害 {Record.TotalDamage:N2}   DPS {Record.Dps:N2}   时长 {Record.DurationMs / 1000d:N2} 秒" : "待加载 · 点击加载后分析所选战斗";
    public string Full => $"{Title}\n{Record.Label}\n{Record.FilePath}\n{Description}";
}

/// <summary>Index rows stay lightweight; only explicit loading asks Runtime for a complete report.</summary>
internal sealed partial class HistoryPage : DockPanel
{
    private readonly HistoryController history;
    private readonly Action<Task> track;
    private readonly Action<string> notify;
    private readonly HistoryList table = new();
    private readonly TextBlock state = Ui.Text("");
    private readonly TextBlock sourceState = Ui.Text("");
    private readonly BattleSummaryView summary;
    private readonly CheckBox selfDetails = new()
    {
        Content = "自拐视为拐", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 18, 6),
        ToolTip = AttributionHints.Timeline(AttributionHints.Self)
    };
    private readonly CheckBox supportDetails = new()
    {
        Content = "直伤归因贡献", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 18, 6),
        ToolTip = AttributionHints.Timeline(AttributionHints.Direct)
    };
    private readonly CheckBox resourceDetails = new()
    {
        Content = "附着资源贡献", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 18, 6),
        ToolTip = AttributionHints.Timeline(AttributionHints.Resource)
    };
    private readonly Button loadButton, liveButton, analysisButton, renameButton, importButton, removeButton, exportButton;
    private readonly Func<string>? logDirectory;
    private HistoryRecord? selectedRecord;
    internal HistoryRecord? EndaxisSelection { get; private set; }
    internal event Action<HistoryRecord?>? EndaxisSelectionChanged;
    internal bool AxisOverlay { get; set; }
    internal event Action? EndaxisRequested;
    internal HistoryList RecordsTable => table;
    private bool refreshing;
    internal event Action<string, string>? SourceRenamed;
    public HistoryPage(HistoryController history, Action<Task> track, Action<string> notify, Action returnLive, BattleSummaryView? summary = null,
        Func<string>? logDirectory = null, SettingsStore? settings = null)
    {
        this.history = history; this.track = track; this.notify = notify;
        this.summary = summary ?? new(); this.logDirectory = logDirectory;
        Button Command(string text, Action action, string hint, bool primary = false)
        {
            var button = Ui.Button(text, () =>
            {
                try { action(); }
                catch (Exception error) { notify(error.Message); }
            }, primary);
            button.ToolTip = hint;
            return button;
        }
        selfDetails.SetResourceReference(Control.ForegroundProperty, "PageForeground");
        selfDetails.IsChecked = settings?.Current.TimelineSelfAttribution == true;
        selfDetails.Click += (_, _) =>
        {
            if (settings == null) return;
            try { settings.Update(current => current with { TimelineSelfAttribution = selfDetails.IsChecked == true }); }
            catch (Exception error) { selfDetails.IsChecked = settings.Current.TimelineSelfAttribution; notify(error.Message); }
        };
        supportDetails.SetResourceReference(Control.ForegroundProperty, "PageForeground");
        supportDetails.IsChecked = settings?.Current.TimelineSupportAttribution == true;
        supportDetails.Click += (_, _) =>
        {
            if (settings == null) return;
            try { settings.Update(current => current with { TimelineSupportAttribution = supportDetails.IsChecked == true }); }
            catch (Exception error) { supportDetails.IsChecked = settings.Current.TimelineSupportAttribution; notify(error.Message); }
        };
        resourceDetails.SetResourceReference(Control.ForegroundProperty, "PageForeground");
        resourceDetails.IsChecked = settings?.Current.TimelineResourceAttribution == true;
        resourceDetails.Click += (_, _) =>
        {
            if (settings is null) return;
            try { settings.Update(current => current with { TimelineResourceAttribution = resourceDetails.IsChecked == true }); }
            catch (Exception error) { resourceDetails.IsChecked = settings.Current.TimelineResourceAttribution; notify(error.Message); }
        };
        void Load(bool details) => track(history.LoadAsync(history.SelectedRecords.Select(row => row.Key), openDetails: details,
            resourceDetails: details && resourceDetails.IsChecked == true,
            supportDetails: details && supportDetails.IsChecked == true, selfDetails: details && selfDetails.IsChecked == true));
        analysisButton = Command("加载战斗时间轴", () => Load(true), "查看时间轴、技能伤害与贡献、武器装备明细和敌方数据。也可双击一条战斗记录。", true);
        loadButton = Command("加载到伤害浮窗", () => Load(false), "分析选中的战斗，并在悬浮窗显示最后选中的一场。");
        liveButton = Command("返回实时", returnLive, "将悬浮窗切回实时数据，保留列表选择。");
        var refresh = Command("刷新记录", () => track(history.RefreshAsync()), "重新扫描战斗日志目录");
        var all = Command("全选", table.SelectAll, "全选记录，也可用 Ctrl 或 Shift 多选。");
        renameButton = Command("重命名文件…", Rename, "重命名源文件及配套输入记录 (F2)");
        var folder = Command("打开所在文件夹", OpenFolder, "在文件资源管理器中定位日志文件");
        removeButton = Command("从列表移除选中记录", () =>
        {
            history.Remove(history.SelectedRecords.Select(row => row.Key));
            RefreshRows();
            if (history.DisplayedKey is null && !AxisOverlay) returnLive();
        }, "从列表移除所选记录，保留原始文件。可重新导入 trace 恢复。");
        importButton = Command("导入 trace…", Import, "引用原文件，加载时计算完整统计。支持多选。");
        exportButton = Command("导出 ZMDLogs 日志…", Export,
            "将最后选中的一场战斗保存为 .log 文件，供 ZMDLogs 上传器上传至 zmdlogs.com。");
        ToolTipService.SetShowOnDisabled(exportButton, true);
        var axis = Command("导入/导出Endaxis工程...", () => EndaxisRequested?.Invoke(),
            "导出选中的战斗或打开已有工程，计算伤害并查看时间轴。");
        BuildLayout(refresh, all, folder, axis);
        BindRecordCommands(folder);
        HistoryColumn.Add(table, "时间", nameof(HistoryRow.Started), row => row.Started, width: 165);
        HistoryColumn.Add(table, "战斗", nameof(HistoryRow.Name), row => row.Name, width: 210);
        HistoryColumn.Add(table, "角色", nameof(HistoryRow.Players), row => row.Players, width: 212);
        HistoryColumn.Add(table, "DMG", nameof(HistoryRow.Damage), row => row.Damage, true, "N0");
        HistoryColumn.Add(table, "DPS", nameof(HistoryRow.Dps), row => row.Dps, true, "N1", 98);
        HistoryColumn.Add(table, "秒", nameof(HistoryRow.Duration), row => row.Duration, true, "N1", 70);
        table.SetRecordLayout(true);
        table.SelectionMode = SelectionMode.Extended;
        table.SelectionChanged += (_, args) =>
        {
            if (refreshing) return;
            history.Select(table.SelectedItems.OfType<HistoryRow>().Select(row => row.Record.Key), args.AddedItems.OfType<HistoryRow>().LastOrDefault()?.Record.Key);
            UpdateState();
        };
        table.MouseDoubleClick += (_, args) =>
        {
            if (args.ChangedButton == MouseButton.Left && args.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(table, source) is ListViewItem { Content: HistoryRow })
                Load(true);
        };
        UpdateState();
    }
    public void RefreshRows()
    {
        var selected = history.SelectedRecords.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
        refreshing = true;
        try
        {
            var rows = history.Records.Select(record => new HistoryRow(record)).ToArray(); table.ItemsSource = rows;
            foreach (var row in rows.Where(row => selected.Contains(row.Record.Key))) table.SelectedItems.Add(row);
        }
        finally { refreshing = false; }
        if (table.SelectedItems.Count == 0 && table.Items.Count > 0) table.SelectedIndex = 0;
        UpdateState();
    }
    private (int Loads, bool Listing, bool Importing) lastActivity;
    public void RefreshActivity()
    {
        if (lastActivity != (history.PendingLoads, history.RecordsPending, history.ImportPending)) UpdateState();
    }
    public void UpdateState()
    {
        lastActivity = (history.PendingLoads, history.RecordsPending, history.ImportPending);
        var selected = history.SelectedRecords; var last = selected.LastOrDefault();
        var activity = history.PendingLoads switch
        {
            > 1 => $" · 正在分析，另有 {history.PendingLoads - 1} 项排队",
            1 => " · 正在分析…",
            _ => history.Busy ? " · 正在索引…" : ""
        };
        state.Text = $"共 {history.Records.Count} 条 · 已选 {selected.Count} 条" + activity;
        loadButton.IsEnabled = analysisButton.IsEnabled = last is not null && !history.RecordsPending && !history.ImportPending;
        removeButton.IsEnabled = exportButton.IsEnabled = last is not null && !history.Busy;
        var exportable = history.Busy ? null : last;
        if (!ReferenceEquals(EndaxisSelection, exportable))
        {
            EndaxisSelection = exportable;
            EndaxisSelectionChanged?.Invoke(exportable);
        }
        renameButton.IsEnabled = last is not null && !history.Busy && selected.Select(row => row.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
        importButton.IsEnabled = !history.ImportPending;
        sourceState.Text = AxisOverlay ? "当前显示：Endaxis 理论模拟" : history.DisplayedKey != null && history.Record is { } record
            ? $"当前显示：历史记录 · {DateTimeOffset.FromUnixTimeMilliseconds(record.StartedAtMs).ToLocalTime():MM-dd HH:mm:ss}"
            : "当前显示：实时日志";
        sourceState.ToolTip = AxisOverlay || history.DisplayedKey is null ? null : history.Record?.Label;
        if (!ReferenceEquals(selectedRecord, last))
        {
            selectedRecord = last;
            summary.SetRecord(last);
            fileName.Text = Path.GetFileName(last?.FilePath) ?? "";
            fileName.ToolTip = last?.FilePath;
        }
    }
    private void OpenFolder()
    {
        var file = history.SelectedRecords.LastOrDefault()?.FilePath;
        var path = file ?? logDirectory?.Invoke();
        if (path is null) return;
        ProcessStartInfo start = new("explorer.exe") { UseShellExecute = false };
        if (file is not null && File.Exists(file)) start.ArgumentList.Add("/select,");
        start.ArgumentList.Add(file is not null && File.Exists(file) ? file : Directory.Exists(path) ? path : Path.GetDirectoryName(path)!);
        Process.Start(start);
    }
    internal void ImportPaths(IEnumerable<string> paths) => track(history.ImportFilesAsync(paths));
    private void Import()
    {
        OpenFileDialog dialog = new() { Title = "导入战斗 trace", Filter = "战斗日志|*.log;*.jsonl|所有文件|*.*", Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) ImportPaths(dialog.FileNames);
    }
    private void Rename()
    {
        if (history.SelectedRecords.LastOrDefault() is not { } row) return;
        var stem = Path.GetFileNameWithoutExtension(row.FilePath);
        var separator = stem.IndexOf(" -- ", StringComparison.Ordinal);
        var current = separator < 0 ? "" : stem[(separator + 4)..];
        var label = Ui.Ask(Window.GetWindow(this), "重命名日志",
            $"为 {Path.GetFileName(row.FilePath)} 设置文件名后缀。\n同一文件中的所有战斗及配套输入记录会一起更名。", current);
        if (label is null) return;
        var destination = history.Rename(row.FilePath, label); SourceRenamed?.Invoke(row.FilePath, destination); RefreshRows(); notify("日志及配套引用已更新。");
    }
    private void Export()
    {
        if (history.SelectedRecords.LastOrDefault() is not { } row) return;
        SaveFileDialog dialog = new() { Title = "导出 ZMDLogs 日志", Filter = "ZMDLogs 战斗日志 (*.log)|*.log", FileName = TraceExportService.DefaultBattleFileName(row), AddExtension = true, DefaultExt = ".log" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            track(ExportAsync(row, dialog.FileName));
    }
    private async Task ExportAsync(HistoryRecord record, string destination)
    {
        await Task.Run(() => TraceExportService.ExportBattle(record, destination, new SkillResourceCatalog(new ResourceFiles(Path.Combine(ProductApplication.ResolveRoot(), "_internal")))));
        notify("已保存单场战斗日志。可用 ZMDLogs 上传器将 .log 文件上传至 zmdlogs.com。");
    }
}
