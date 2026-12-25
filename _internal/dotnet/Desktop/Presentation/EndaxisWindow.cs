using System.IO;
using System.Windows;
using System.Windows.Controls;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Endaxis;
using EndfieldLogs.Runtime.History;
using Microsoft.Win32;

namespace EndfieldLogs.Desktop.Presentation;

/// <summary>工程只存在于此窗口。每次计算使用打开时读取的同一份工程内容。</summary>
internal sealed partial class EndaxisWindow : Window
{
    private readonly EndaxisClient client;
    private readonly Action<Task> track;
    private readonly Action clearOverlay;
    private HistoryRecord? selected;
    private readonly Button save, open, reload, calculate, cancel, overlay, timeline, live;
    private AxisDocument? document;
    private EvidenceObject? result;
    private CancellationTokenSource? running;
    private string? path;
    private bool closed, previewing, overlayAvailable;
    internal bool Busy => running != null;

    internal EndaxisWindow(EndaxisClient client, SettingsStore settings, Action<Task> track,
        Action<EvidenceObject> showOverlay, Action<EvidenceObject> showTimeline, Action clearOverlay)
    {
        this.client = client; this.track = track; this.clearOverlay = clearOverlay;
        Title = "Endaxis · 本地模拟"; Width = 920; Height = 650; MinWidth = 680; MinHeight = 510;
        WindowPlacement.Initialize(this);
        Ui.ApplyAppearance(this, settings.Current.ThemeMode, settings.Current.FontPercent);
        save = Ui.Button("导出战斗为工程…", Export);
        save.ToolTip = "将战斗日志中最后选中的一场保存为 Endaxis JSON，并打开新工程";
        open = Ui.Button("打开工程…", Open);
        reload = Ui.Button("重新读取", () => LoadProject(path!));
        reload.ToolTip = "重新加载外部编辑的文件，并清除本次计算结果";
        calculate = Ui.Button("计算", Simulate, true);
        cancel = Ui.Button("取消", () => running?.Cancel());
        timeline = Ui.Button("打开战斗时间轴", () => showTimeline(result!), true);
        overlay = Ui.Button("显示到浮窗", () => showOverlay(result!));
        overlay.ToolTip = "用当前方案预览伤害统计，切换方案或关闭窗口后结束预览";
        live = Ui.Button("恢复实时", clearOverlay);
        Content = BuildLayout();
        scenarios.SelectionChanged += (_, _) =>
        {
            if (Busy || document == null) return;
            ResetResult();
            status.Text = "已切换方案，请重新计算。";
            UpdateState();
        };
        Closed += (_, _) => { closed = true; running?.Cancel(); ReleasePreview(); };
        UpdateState();
    }

    internal void SetSelection(HistoryRecord? record)
    {
        selected = record;
        var row = record == null ? null : new HistoryRow(record);
        selection.Text = row == null ? "请在战斗日志中选择一场战斗" :
            row.Name == row.Started ? row.Title : $"{row.Started} · {row.Title}";
        selection.ToolTip = row?.Full;
        save.IsEnabled = !Busy && selected != null;
    }

    internal void SetOverlayState(bool enabled, bool active, bool historical)
    {
        overlayAvailable = enabled;
        previewing = active;
        source.Text = !enabled ? "伤害浮窗未启用" : "伤害浮窗 · " +
            (active ? "当前方案" : historical ? "历史战斗" : "实时日志");
        source.ToolTip = !enabled ? "请在悬浮窗设置中启用伤害统计" : null;
        UpdateState();
    }

    private void ReleasePreview()
    {
        if (previewing) clearOverlay();
    }

    private void ResetResult()
    {
        ReleasePreview();
        result = null;
        players.ItemsSource = null;
        totals.Text = "";
        events = null;
        calculation = null;
        SelectView(View.Damage);
    }

    private void UpdateState()
    {
        var ready = !Busy && result != null;
        save.IsEnabled = !Busy && selected != null;
        var multiple = document?.Scenarios.Count > 1;
        scenarios.Visibility = scenarioLabel.Visibility = multiple ? Visibility.Visible : Visibility.Collapsed;
        scenarios.IsEnabled = calculate.IsEnabled = !Busy && scenarios.SelectedItem != null;
        calculate.Content = multiple ? "计算方案" : "计算";
        reload.IsEnabled = !Busy && path != null;
        open.IsEnabled = !Busy;
        cancel.Visibility = progress.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        progress.IsIndeterminate = Busy;
        calculate.Visibility = Busy || document == null ? Visibility.Collapsed : Visibility.Visible;
        timeline.IsEnabled = ready;
        overlay.IsEnabled = ready && overlayAvailable && !previewing;
        live.IsEnabled = previewing;
        footer.Visibility = document != null || ready ? Visibility.Visible : Visibility.Collapsed;
        tabs[View.Events].IsEnabled = tabs[View.Damage].IsEnabled = ready;
        tabs[View.Calculation].IsEnabled = calculation != null;
        tabBar.IsEnabled = !Busy;
        tabs[View.Export].Visibility = export == null ? Visibility.Collapsed : Visibility.Visible;
        tabs[View.Calculation].Content = TabLabel("计算说明", calculation);
        tabs[View.Export].Content = TabLabel("导出说明", export);
        tabBar.Visibility = ready || export != null || calculation != null ? Visibility.Visible : Visibility.Collapsed;
        fileName.Text = path == null ? "请选择 Endaxis 工程文件（.json 或 .endaxis）" : Path.GetFileName(path);
        fileName.ToolTip = path;
        nextStep.Text = Busy ? "正在处理，请稍候…" : document == null ? "导出一场战斗，或打开已有工程" :
            multiple ? "选择方案后点击「计算方案」" : "点击「计算」开始本地模拟";
    }

    private void Open()
    {
        OpenFileDialog dialog = new() { Title = "打开 Endaxis 工程", Filter = "Endaxis 工程|*.json;*.endaxis|全部文件|*.*" };
        if (!Busy && dialog.ShowDialog(this) == true) LoadProject(dialog.FileName);
    }

    private void LoadProject(string file)
    {
        var previous = path == file ? scenarios.SelectedValue as string : null;
        path = file;
        Run("正在校验工程…", token => client.OpenAsync(file, token),
            loaded => BindProject(file, loaded, previous), clearProject: true);
    }

    internal void BindProject(string file, AxisDocument loaded, string? previous = null, AxisResult? exported = null)
    {
        path = file;
        document = loaded;
        scenarios.ItemsSource = loaded.Scenarios;
        scenarios.SelectedItem = loaded.Scenarios.FirstOrDefault(s => s.Id == previous)
            ?? loaded.Scenarios.First(s => s.Id == loaded.Active);
        export = exported;
        status.Text = exported != null ? "已保存并打开导出的工程，可直接计算。" :
            loaded.Scenarios.Count > 1 ? $"工程包含 {loaded.Scenarios.Count} 个方案，每次只计算选中的方案。" :
            "已打开工程。外部编辑后请点击「重新读取」。";
        SelectView(export == null ? View.Damage : View.Export);
        UpdateState();
    }

    private void Export()
    {
        if (selected is not { } record || Busy) return;
        SaveFileDialog dialog = new() { Title = "导出所选战斗为 Endaxis 工程", Filter = "Endaxis 工程|*.json",
            FileName = Path.GetFileNameWithoutExtension(TraceExportService.DefaultBattleFileName(record)) + ".endaxis.json" };
        if (dialog.ShowDialog(this) != true) return;
        path = dialog.FileName;
        var target = dialog.FileName;
        Run("正在分析选中战斗并校验工程…", async token =>
        {
            var response = await client.ExportAsync(record, target, token);
            return (response, project: await client.OpenAsync(target, token));
        }, exported => BindProject(target, exported.project, exported: exported.response), clearProject: true);
    }

    private void Simulate()
    {
        if (document is not { } input || scenarios.SelectedItem is not AxisScenario scene) return;
        Run("正在模拟并核对贡献…", token => client.SimulateAsync(input, scene.Id, token), Present);
    }

    internal void Present(AxisResult response)
    {
        calculation = response;
        result = response.Snapshot;
        status.Text = response.Summary;
        SelectView(result == null ? View.Calculation : View.Damage);
        UpdateState();
        if (result?.Get("battle") is not EvidenceObject battle) return;
        totals.Text = $"DMG {EvidenceView.Format(battle.Get("total_damage"), "N2")}    DPS {EvidenceView.Format(battle.Get("total_dps"), "N2")}    计时 {EvidenceView.Format(battle.Get("axis_seconds"), "N2")} 秒";
        var total = EvidenceView.Number(battle.Get("total_damage"));
        players.ItemsSource = BattleSummaryView.Rows(result).Select(p => new
        {
            p.Name, p.Damage, Share = total > 0 ? p.Damage / total : null, p.RDamage, p.Dps, p.RDps
        }).ToArray();
    }

    private void Run<T>(string text, Func<CancellationToken, Task<T>> work, Action<T> accept, bool clearProject = false)
    {
        if (Busy || closed) return;
        running = new(); ResetResult();
        if (clearProject) { document = null; scenarios.ItemsSource = null; export = null; }
        status.Text = text; UpdateState();
        track(ExecuteAsync(running));
        async Task ExecuteAsync(CancellationTokenSource operation)
        {
            try
            {
                var output = await Task.Run(() => work(operation.Token), operation.Token);
                operation.Token.ThrowIfCancellationRequested();
                if (!closed) accept(output);
            }
            catch (OperationCanceledException) { status.Text = "已取消"; }
            catch (Exception error)
            {
                status.Text = "处理失败，请检查工程文件或方案。";
                if (clearProject) ShowMessage(error.Message);
                else
                {
                    calculation = new("计算失败", [error.Message]);
                    SelectView(View.Calculation);
                }
            }
            finally { operation.Dispose(); running = null; if (!closed) UpdateState(); }
        }
    }
}
