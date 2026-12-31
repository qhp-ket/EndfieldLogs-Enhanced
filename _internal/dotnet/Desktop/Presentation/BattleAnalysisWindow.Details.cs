using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleAnalysisWindow
{
    internal sealed record HitRow(double? Time, string Skill, string Target, double? Damage, double? Basis, string Split, string Element, double? Resistance, double? Poise, EvidenceObject Evidence)
    {
        public string Arts => BattleDetails.StatusArts(Evidence);
    }
    private DataGridColumn statusArtsColumn = null!;
    private readonly Grid analysisArea = new();
    private readonly TabControl pages = new();
    private readonly TabControl detailTabs = new();
    private readonly GridSplitter divider = new() { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Background = new SolidColorBrush(Color.FromArgb(35, 128, 128, 128)) };
    private Button maximizeDetails = null!;
    private IReadOnlyList<TimelineMark> selectedMarks = [];
    private EvidenceObject[]? selectedRows;
    private EvidenceObject? selectedHit;
    private readonly bool[] detailDirty = [true, true, true, true];
    private double detailHeight = 240;
    private bool detailsMaximized;
    internal bool DetailsExpanded { get; private set; }
    internal DataGrid HitTable { get { EnsureDetails(2); return hits; } }
    internal DataGrid ContributionTable { get { EnsureDetails(1); return contributions; } }
    internal string RawEvidence { get { EnsureDetails(3); return raw.Text; } }
    internal string OverviewEvidence { get { EnsureDetails(0); return overview.Text; } }
    internal TabControl DetailsPages => detailTabs;
    internal double DetailsHeight => analysisArea.RowDefinitions[2].ActualHeight;
    private void InitializeDetails()
    {
        analysisArea.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        analysisArea.RowDefinitions.Add(new() { Height = new(0) }); analysisArea.RowDefinitions.Add(new() { Height = new(0) });
        Grid.SetRow(divider, 1); analysisArea.Children.Add(divider);
        Grid.SetRow(detailTabs, 2); analysisArea.Children.Add(detailTabs);
        detailTabs.SetResourceReference(Control.TemplateProperty, "DetailTabs");
        maximizeDetails = Ui.Button("最大化详情", () => MaximizeDetails(!detailsMaximized));
        var collapse = Ui.Button("收起详情", () => SetDetails(false));
        maximizeDetails.Margin = new(6, 0, 6, 3);
        collapse.Margin = new(0, 0, 0, 3);
        detailTabs.Tag = new StackPanel { Orientation = Orientation.Horizontal, Children = { maximizeDetails, collapse } };
        var allocation = InitializeAllocation();
        detailTabs.Items.Add(new TabItem { Header = "事件概况", Content = overview }); detailTabs.Items.Add(new TabItem { Header = "贡献分配", Content = allocation });
        detailTabs.Items.Add(new TabItem { Header = "逐击证据", Content = hits }); detailTabs.Items.Add(new TabItem { Header = "原始证据", Content = raw });
        detailTabs.SelectedIndex = 0;
        Ui.Column(hits, "时间／s", nameof(HitRow.Time), true, "N3"); Ui.Column(hits, "技能", nameof(HitRow.Skill), width: 210);
        Ui.Column(hits, "目标／实例", nameof(HitRow.Target), width: 170); Ui.Column(hits, "DMG", nameof(HitRow.Damage), true, "N2"); Ui.Column(hits, "rD 基数", nameof(HitRow.Basis), true, "N4");
        hits.Columns.Add(new DataGridTemplateColumn { Header = "rDMG 分配", Width = 286, MinWidth = 110,
            SortMemberPath = nameof(HitRow.Split), CellTemplate = (DataTemplate)((FrameworkElement)Content).FindResource("HitSplit") });
        hits.AddHandler(Button.ClickEvent, new RoutedEventHandler((_, args) =>
        {
            if (args.OriginalSource is not Button { CommandParameter: HitRow hit }) return;
            args.Handled = true;
            OpenHitAllocation(hit);
        }));
        Ui.Column(hits, "状态增益中的源石技艺", nameof(HitRow.Arts), width: 260);
        statusArtsColumn = hits.Columns[^1];
        Ui.Column(hits, "元素", nameof(HitRow.Element));
        Ui.Column(hits, "本击抗性／点", nameof(HitRow.Resistance), true, "N2", 140); Ui.Column(hits, "核心匹配失衡值", nameof(HitRow.Poise), true, "N2", 150);
        hits.SelectionChanged += (_, _) =>
        {
            if (hits.SelectedItem is not HitRow hit) return;
            selectedHit = hit.Evidence; detailDirty[3] = true;
            if (DetailsExpanded && detailTabs.SelectedIndex == 3) EnsureDetails(3);
        };
        detailTabs.SelectionChanged += (_, args) =>
        {
            if (!ReferenceEquals(args.Source, detailTabs)) return;
            if (detailTabs.SelectedIndex == 2) ClearHitAllocation();
            if (DetailsExpanded) EnsureDetails(detailTabs.SelectedIndex);
        };
        divider.DragCompleted += (_, _) => { if (DetailsExpanded && !detailsMaximized) detailHeight = Math.Max(100, DetailsHeight); };
        SetDetails(false);
    }
    internal void SetDetails(bool expanded)
    {
        if (DetailsExpanded && !detailsMaximized && DetailsHeight > 0) detailHeight = Math.Max(100, DetailsHeight);
        DetailsExpanded = expanded; detailsMaximized = false; pages.Visibility = Visibility.Visible;
        analysisArea.RowDefinitions[0].Height = new(1, GridUnitType.Star);
        analysisArea.RowDefinitions[1].Height = new(expanded ? 6 : 0);
        analysisArea.RowDefinitions[2].Height = new(expanded ? Math.Clamp(detailHeight, 100, Math.Max(100, analysisArea.ActualHeight - 120)) : 0);
        detailTabs.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed; divider.Visibility = detailTabs.Visibility;
        maximizeDetails.Content = "最大化详情";
        if (expanded) EnsureDetails(detailTabs.SelectedIndex);
    }
    internal void MaximizeDetails(bool maximized)
    {
        if (!DetailsExpanded) SetDetails(true);
        if (maximized && !detailsMaximized && DetailsHeight > 0) detailHeight = Math.Max(100, DetailsHeight);
        detailsMaximized = maximized; maximizeDetails.Content = maximized ? "还原详情" : "最大化详情";
        pages.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        divider.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        analysisArea.RowDefinitions[0].Height = maximized ? new(0) : new(1, GridUnitType.Star);
        analysisArea.RowDefinitions[1].Height = new(maximized ? 0 : 6);
        analysisArea.RowDefinitions[2].Height = maximized ? new(1, GridUnitType.Star) : new(Math.Clamp(detailHeight, 100, Math.Max(100, analysisArea.ActualHeight - 120)));
    }
    private void ShowMarks(IReadOnlyList<TimelineMark> marks)
    {
        if (!ReferenceEquals(selectedMarks, marks)) ClearHitAllocation();
        selectedMarks = marks; selectedRows = null; selectedHit = focusedHit?.Evidence;
        Array.Fill(detailDirty, true);
        // Do not retain a potentially very large serialized previous selection while it is hidden.
        raw.Clear();
        if (DetailsExpanded) EnsureDetails(detailTabs.SelectedIndex);
    }
    private void EnsureDetails(int page)
    {
        if (page < 0 || page >= detailDirty.Length || !detailDirty[page] || (page != 1 && selectedMarks.Count == 0)) return;
        var useFrames = frames.IsChecked == true;
        if (page == 0)
        {
            overview.Text = string.Join("\n\n", selectedMarks.Select(mark => BattleDetails.Description(mark, useFrames)));
            detailDirty[page] = false; return;
        }
        var rows = selectedRows ??= selectedMarks.SelectMany(mark => mark.Evidence).Distinct().ToArray();
        if (page == 3)
        {
            raw.Text = selectedHit is { } hit ? PythonSortedJson.Serialize(hit) : string.Join("\n\n", rows.Select(row => PythonSortedJson.Serialize(row)));
            detailDirty[page] = false; return;
        }
        if (page == 1)
        {
            DisplayAllocation(rows, useFrames);
            detailDirty[page] = false; return;
        }
        hits.Columns[0].Header = useFrames ? "时间／F（30F/s）" : "时间／s";
        statusArtsColumn.Visibility =
            rows.Any(row => row.Get("status_arts") is EvidenceArray { Items.Count: > 0 }) ? Visibility.Visible : Visibility.Collapsed;
        hits.ItemsSource = rows.Where(row => EvidenceView.Text(row.Get("event_type")) == "damage").Select(row =>
        {
            var stamp = BattleEvidence.Number(row.Get("ts_ms_from_start"));
            var split = string.Join("；", EvidenceView.Rows(row.Get("rdps_contributions")).Select(BattleDetails.ShareText));
            var skill = TimelineSkills.Label(EvidenceView.Text(row.Get("event_key")), EvidenceView.Text(row.Get("event_name")),
                EvidenceView.Text(row.Get("source_character_key"))).Name;
            return new HitRow(stamp / 1000 * (useFrames ? 30 : 1), skill, EnemyObservations.Label(row), BattleEvidence.Number(row.Get("value")), BattleEvidence.Number(row.Get("rdps_basis_value")), split.Length > 0 ? split : "未知",
                EnemyObservations.Elements.FirstOrDefault(element => element.Key == EvidenceView.Text(row.Get("damage_element"))).Name ?? "未知属性", EnemyObservations.HitResistance(row),
                row.Get("poise_damage") is EvidenceObject poise ? BattleEvidence.Number(poise.Get("current_value")) : null, row);
        }).ToArray();
        detailDirty[page] = false;
    }
}
