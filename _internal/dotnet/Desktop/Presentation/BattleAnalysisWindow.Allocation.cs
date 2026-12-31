using System.Windows;
using System.Windows.Controls;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleAnalysisWindow
{
    private readonly CheckBox entireBattle = new() { Content = "整场战斗", Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox showItems = new() { Content = "武器装备明细", Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
        ToolTip = "按贡献者查看该范围内的武器词条、装备属性和套装效果。各项贡献已计入直伤区或拐力区。" };
    private readonly TextBlock allocationSummary = Ui.Text("尚未选择技能块");
    private readonly ScrollViewer itemScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
    private readonly ItemTableOrder allocationOrder = new();
    private Button returnToHits = null!;
    private ContributionSummary? battleShares;
    private HitRow? focusedHit;
    private bool priorItemMode, allocationDark;
    private int allocationFont = 100;

    private DockPanel InitializeAllocation()
    {
        DockPanel allocation = new(), scope = new();
        DockPanel.SetDock(scope, Dock.Top);
        returnToHits = Ui.Button("返回逐击", () => detailTabs.SelectedIndex = 2);
        returnToHits.Visibility = Visibility.Collapsed;
        returnToHits.Padding = new(9, 3, 9, 3);
        scope.Children.Add(returnToHits);
        foreach (var box in new[] { entireBattle, showItems })
        {
            box.SetResourceReference(Control.ForegroundProperty, "PageForeground");
            box.Click += (_, _) => { detailDirty[1] = true; EnsureDetails(1); };
            scope.Children.Add(box);
        }
        allocationSummary.VerticalAlignment = VerticalAlignment.Center;
        allocationSummary.TextWrapping = TextWrapping.NoWrap;
        allocationSummary.TextTrimming = TextTrimming.CharacterEllipsis;
        scope.Children.Add(allocationSummary);
        allocation.Children.Add(scope);
        Grid body = new();
        body.Children.Add(contributions);
        body.Children.Add(itemScroll);
        allocation.Children.Add(body);
        Ui.Column(contributions, "贡献者", nameof(ContributionShare.Name), width: 200);
        Ui.Column(contributions, "rDMG", nameof(ContributionShare.Value), true, "N4");
        Ui.Column(contributions, "占已分配 rDMG（%）", nameof(ContributionShare.Percent), true, "N2", 180);
        Ui.Column(contributions, "直伤区", nameof(ContributionShare.Attacker), true, "N4");
        Ui.Column(contributions, "拐力区", nameof(ContributionShare.Support), true, "N4");
        Ui.Column(contributions, "资源区", nameof(ContributionShare.Resource), true, "N4");
        return allocation;
    }

    // Use the clicked row's evidence, not its visual index or the first hit of the skill.
    private void OpenHitAllocation(HitRow hit)
    {
        hits.SelectedItem = hit;
        selectedHit = hit.Evidence;
        focusedHit = hit;
        priorItemMode = showItems.IsChecked == true;
        showItems.IsChecked = true;
        entireBattle.Visibility = Visibility.Collapsed;
        returnToHits.Visibility = Visibility.Visible;
        detailDirty[1] = detailDirty[3] = true;
        detailTabs.SelectedIndex = 1;
    }

    private void ClearHitAllocation()
    {
        if (focusedHit == null) return;
        focusedHit = null;
        showItems.IsChecked = priorItemMode;
        returnToHits.Visibility = Visibility.Collapsed;
        entireBattle.Visibility = Visibility.Visible;
        itemScroll.Content = null;
        detailDirty[1] = true;
    }

    private void ApplyAllocationAppearance(bool dark, int font)
    {
        allocationDark = dark;
        allocationFont = font;
        if (showItems.IsChecked != true) return;
        detailDirty[1] = true;
        if (DetailsExpanded && detailTabs.SelectedIndex == 1) EnsureDetails(1);
    }

    private void DisplayAllocation(EvidenceObject[] rows, bool useFrames)
    {
        var all = focusedHit == null && entireBattle.IsChecked == true;
        var summary = focusedHit is { } hit ? BattleEvidence.Summary([hit.Evidence])
            : all ? battleShares ??= BattleEvidence.Summary(EvidenceView.Rows(snapshot.Get("timeline_events")))
            : BattleEvidence.Summary(rows);
        var title = "";
        if (focusedHit is { } current)
        {
            var time = BattleEvidence.Number(current.Evidence.Get("ts_ms_from_start")) is { } ms
                ? BattleDetails.Time(ms, useFrames) : "时间未知";
            title = $"本击  {time}  {current.Skill}  ·  ";
        }
        allocationSummary.Text = !all && focusedHit == null && selectedMarks.Count == 0
            ? "选择技能块或勾选「整场战斗」查看贡献。"
            : $"{title}DMG {summary.Damage:N2}  ·  rD 基数 {BattleDetails.Number(summary.Basis)}  ·  已分配 {summary.Allocated:N2}  ·  有分配证据 {summary.Covered}/{summary.Hits} 击";
        allocationSummary.ToolTip = allocationSummary.Text;
        contributions.Columns[5].Visibility = summary.Contributions.Any(c => c.Resource.HasValue) ? Visibility.Visible : Visibility.Collapsed;
        contributions.ItemsSource = summary.Contributions;
        var expanded = showItems.IsChecked == true;
        contributions.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        itemScroll.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        itemScroll.Content = expanded ? ItemContributionTable.Shares(CompositionPage.Details, summary, allocationDark, allocationFont / 100d, allocationOrder) : null;
        if (expanded) itemScroll.ScrollToHome();
    }
}
