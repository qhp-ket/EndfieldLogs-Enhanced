using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class SkillCompositionPage : DockPanel
{
    internal sealed record SkillRow(string Owner, string Character, string Category, string Skill, double? Count, double? Damage, double? Percent, double? Average, double? Maximum)
    {
        public double? Weight { get; init; }
        public string Section { get; init; } = "";
        public string? MergedNames { get; init; }
        public string Tooltip => string.Join(" · ", new[] { Character, Category, Skill }
            .Where(name => name.Length > 0 && !name.Contains('_') && !name.Contains("::")).Distinct())
            + (MergedNames is { Length: > 0 } ? "\n" + MergedNames : "");
        public Brush Accent { get; init; } = Brushes.Transparent;
        public Brush Tint { get; init; } = Brushes.Transparent;
        public BitmapSource? Portrait { get; init; }
        public double PortraitSize { get; init; }
    }
    internal DataGrid Table { get; } = Ui.Table();
    internal ComboBox Character { get; } = new() { MinWidth = 140, Margin = new(0, 4, 0, 8) };
    internal ComboBox Section { get; } = new() { MinWidth = 128, ItemsSource = new[] { "总贡献", "直伤贡献", "拐力贡献", "资源贡献" }, SelectedIndex = 0 };
    internal CheckBox Merge { get; } = new() { Content = "合并同一分类" };
    internal TextBlock Total { get; } = Ui.Text("");
    private readonly TextBlock empty;
    private readonly Dictionary<string, int> order;
    private readonly Dictionary<string, double> totals;
    private readonly double team;
    private readonly bool contribution;
    private readonly int amountColumn;
    private readonly DataGridColumn? weightColumn;
    private readonly DataGridColumn shareColumn;
    private bool showWeight = true;
    private readonly Lazy<SkillRow[]> rows, merged;
    private BattlePalette palette = new(false);
    private AvatarCache? avatars;
    private double size;
    private bool ready;

    internal void ApplyPresentation(AvatarCache avatars, bool portraits, int portraitPercent, int fontPercent, bool dark)
    {
        this.avatars = avatars;
        size = portraits ? 24 * Math.Clamp(portraitPercent / 100d, .5, 3) : 0;
        palette = new BattlePalette(dark);
        Table.Columns[1].MinWidth = 22 + 55 * fontPercent / 100d;
        if (contribution) Table.Columns[3].MinWidth = 25 + 55 * fontPercent / 100d;
        for (int i = amountColumn; i < Table.Columns.Count; i++)
            Table.Columns[i].MinWidth = 22 + (Equals(Table.Columns[i].Header, "次数") ? 30 : 76) * fontPercent / 100d;
        Table.MinRowHeight = Math.Max(16 * fontPercent / 100d + 8, size + 8);
        Filter();
    }

    public SkillCompositionPage(EvidenceObject snapshot, bool contribution = false, ResourceFiles? resources = null)
    {
        this.contribution = contribution;
        amountColumn = contribution ? 4 : 3;
        empty = Ui.Text(contribution ? "没有该范围的技能贡献" : "没有技能伤害统计");
        static string Text(EvidenceObject row, string key) => EvidenceView.Text(row.Get(key));
        var players = BattleEvidence.Squad(snapshot);
        totals = players.ToDictionary(row => Text(row, "character_key"), row => BattleEvidence.Number(row.Get(contribution ? "total_rd" : "total_damage")) ?? 0);
        team = !contribution && snapshot.Get("battle") is EvidenceObject battle && BattleEvidence.Number(battle.Get("total_damage")) is > 0 and var total
            ? total : totals.Values.Sum();
        SkillRow[] Credits(bool combine) => SkillContributionComposition.Build(snapshot, resources, combine)
            .Select(row => new SkillRow(row.Owner, row.Character, row.Category, row.Skill,
                row.Count, row.Total, null, row.Total / row.Count, row.Maximum) { Section = row.Section, Weight = row.Weight }).ToArray();
        rows = new(() => contribution ? Credits(false) : SkillComposition.Build(snapshot).Select(row => new SkillRow(Text(row, "character_key"), Text(row, "display_character"), Text(row, "category"), Text(row, "display_skill"),
                BattleEvidence.Number(row.Get("cast_count")), BattleEvidence.Number(row.Get("total_damage")), null, BattleEvidence.Number(row.Get("avg_damage")), BattleEvidence.Number(row.Get("max_damage")))).ToArray());
        merged = new(() => contribution ? Credits(true) :
            rows.Value.GroupBy(r => (r.Owner, r.Section, r.Category)).Select(Combine).ToArray());
        var options = new[] { new KeyValuePair<string, string>("", "全部角色") }.Concat(players.Select(row => new KeyValuePair<string, string>(Text(row, "character_key"), TimelineSkills.CharacterName(Text(row, "character_key"), Text(row, "character_name"))))).ToArray();
        order = options.Skip(1).Select((pair, index) => (pair.Key, index)).ToDictionary(x => x.Key, x => x.index);
        Character.HorizontalAlignment = HorizontalAlignment.Left;
        Character.SetResourceReference(Control.ForegroundProperty, "PageForeground");
        Character.ItemsSource = options; Character.DisplayMemberPath = "Value"; Character.SelectedValuePath = "Key"; Character.SelectedIndex = 0;
        WrapPanel filters = new();
        Section.SetResourceReference(Control.ForegroundProperty, "PageForeground");
        Merge.SetResourceReference(Control.ForegroundProperty, "PageForeground");
        Total.FontWeight = FontWeights.SemiBold;
        foreach (FrameworkElement element in new FrameworkElement[] { Character, Section, Merge, Total })
        {
            if (element == Section && !contribution) continue;
            element.Margin = new(0, 4, 16, 8);
            element.VerticalAlignment = VerticalAlignment.Center;
            filters.Children.Add(element);
        }
        SetDock(filters, Dock.Top); Children.Add(filters); SetDock(empty, Dock.Top); Children.Add(empty);
        Ui.Column(Table, "角色", nameof(SkillRow.Character), width: 160); Ui.Column(Table, "分类", nameof(SkillRow.Category), width: 80); Ui.Column(Table, "技能", nameof(SkillRow.Skill), width: 240);
        if (contribution) Ui.Column(Table, "贡献分区", nameof(SkillRow.Section), width: 100);
        Ui.Column(Table, contribution ? "贡献" : "总伤害", nameof(SkillRow.Damage), true, "N0", 120);
        if (contribution)
        {
            Ui.Column(Table, "权重总和", nameof(SkillRow.Weight), true, "0.###", 100);
            weightColumn = Table.Columns[^1];
            weightColumn.Visibility = Visibility.Collapsed;
        }
        Ui.Column(Table, "全队占比", nameof(SkillRow.Percent), true, "0.00'%'", 110);
        shareColumn = Table.Columns[^1];
        Ui.Column(Table, "次数", nameof(SkillRow.Count), true, "N0", 70);
        Ui.Column(Table, "平均单次", nameof(SkillRow.Average), true, "N1", 110);
        Ui.Column(Table, "最大单次", nameof(SkillRow.Maximum), true, "N0", 110);
        var container = new FrameworkElementFactory(typeof(DockPanel));
        var marker = new FrameworkElementFactory(typeof(Border));
        marker.SetBinding(Border.BackgroundProperty, new Binding(nameof(SkillRow.Accent)));
        marker.SetValue(WidthProperty, 5d);
        marker.SetValue(MarginProperty, new Thickness(0, 2, 5, 2));
        marker.SetValue(DockPanel.DockProperty, Dock.Left);
        container.AppendChild(marker);
        var portrait = new FrameworkElementFactory(typeof(Image)); portrait.SetBinding(Image.SourceProperty, new Binding(nameof(SkillRow.Portrait)));
        portrait.SetBinding(WidthProperty, new Binding(nameof(SkillRow.PortraitSize))); portrait.SetBinding(HeightProperty, new Binding(nameof(SkillRow.PortraitSize))); portrait.SetValue(MarginProperty, new Thickness(4)); portrait.SetValue(DockPanel.DockProperty, Dock.Left); container.AppendChild(portrait);
        var name = new FrameworkElementFactory(typeof(TextBlock)); name.SetBinding(TextBlock.TextProperty, new Binding(nameof(SkillRow.Character))); name.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center); name.SetValue(MarginProperty, new Thickness(3)); name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis); container.AppendChild(name);
        Table.Columns[0] = new DataGridTemplateColumn { Header = "角色", Width = 160, SortMemberPath = nameof(SkillRow.Character), CellTemplate = new DataTemplate { VisualTree = container } };
        Table.ClearValue(DataGrid.RowBackgroundProperty);
        Table.ClearValue(DataGrid.AlternatingRowBackgroundProperty);
        Style style = new(typeof(DataGridRow));
        style.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(SkillRow.Tooltip))));
        style.Setters.Add(new Setter(BackgroundProperty, new Binding(nameof(SkillRow.Tint))));
        Table.RowStyle = style;
        ConfigureHeaders();
        Children.Add(Table);
        Character.SelectionChanged += (_, _) => Filter();
        Section.SelectionChanged += (_, _) => Filter();
        Merge.Checked += (_, _) => Filter();
        Merge.Unchecked += (_, _) => Filter();
        if (contribution) Loaded += (_, _) => { if (!ready) { ready = true; Filter(); } };
        else { ready = true; Filter(); }
    }

    private void ConfigureHeaders()
    {
        ContextMenu menu = new();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            foreach (var column in Table.Columns.OrderBy(c => c.DisplayIndex))
            {
                if (column == weightColumn && Section.SelectedIndex != 3) continue;
                var visible = column.Visibility == Visibility.Visible;
                MenuItem entry = new() { Header = column.Header, IsCheckable = true, IsChecked = visible,
                    StaysOpenOnClick = true };
                entry.Click += (_, _) =>
                {
                    if (column == weightColumn) showWeight = entry.IsChecked;
                    column.Visibility = entry.IsChecked ? Visibility.Visible : Visibility.Collapsed;
                    UpdateEnabled();
                };
                menu.Items.Add(entry);
            }
            UpdateEnabled();
        };
        void UpdateEnabled()
        {
            var last = Table.Columns.Count(c => c.Visibility == Visibility.Visible) == 1;
            foreach (MenuItem entry in menu.Items) entry.IsEnabled = !last || !entry.IsChecked;
        }
        var header = new Style(typeof(DataGridColumnHeader), Table.ColumnHeaderStyle);
        header.Setters.Add(new Setter(ContextMenuProperty, menu));
        header.Setters.Add(new Setter(ToolTipProperty, contribution
            ? "右键选择显示列。次数按产生贡献的伤害施放统计，同次施放的多段伤害合并计算。" : "右键选择显示列"));
        Table.ColumnHeaderStyle = header;
        Style numeric = new(typeof(DataGridColumnHeader), header);
        numeric.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
        foreach (var column in Table.Columns.Skip(amountColumn)) column.HeaderStyle = numeric;
        if (weightColumn != null)
        {
            var weightHeader = new Style(typeof(DataGridColumnHeader), numeric);
            weightHeader.Setters.Add(new Setter(ToolTipProperty,
                "按实际消耗量和来源比例累计。同一批资源命中多个目标或持续生效，只计一次。"));
            weightColumn.HeaderStyle = weightHeader;
        }
    }

    private static SkillRow Combine(IGrouping<(string Owner, string Section, string Category), SkillRow> group)
    {
        var amount = group.Sum(r => r.Damage);
        var count = group.Sum(r => r.Count);
        return group.First() with { Skill = group.Count() == 1 ? group.First().Skill : $"合计（{group.Count()} 项）",
            MergedNames = group.Count() == 1 ? null : string.Join("\n", group.Select(r => r.Skill)
                .Where(name => !name.Contains('_') && !name.Contains("::")).Distinct()), Damage = amount, Count = count,
            Average = count > 0 ? amount / count : null, Maximum = group.Max(r => r.Maximum) };
    }

    private Brush Bar(int index, double share)
    {
        if (share <= 0) return Brushes.Transparent;
        var color = palette.Tint(index).Color;
        LinearGradientBrush bar = new() { StartPoint = new(0, 0), EndPoint = new(1, 0),
            GradientStops = { new(color, 0), new(color, share), new(Colors.Transparent, share), new(Colors.Transparent, 1) } };
        bar.Freeze();
        return bar;
    }

    private void Filter()
    {
        if (!ready) return;
        var owner = Character.SelectedValue as string ?? "";
        var section = Section.SelectedIndex switch { 1 => "直伤区", 2 => "拐力区", 3 => "资源区", _ => "" };
        var data = Merge.IsChecked == true ? merged.Value : rows.Value;
        var selected = data.Where(r => (owner == "" || owner == r.Owner) && (section == "" || section == r.Section)).ToArray();
        var whole = !contribution && team > 0 ? team : data.Sum(r => r.Damage) ?? 0;
        var sum = selected.Sum(r => r.Damage) ?? 0;
        if (owner == "" && section == "") sum = whole;
        else if (!contribution && totals.GetValueOrDefault(owner) > 0) sum = totals[owner];
        var max = selected.Select(r => r.Damage ?? 0).DefaultIfEmpty().Max();
        Total.Text = $"{(contribution ? Section.SelectedItem : "总伤害")}  {sum:N0}" +
            (whole > 0 && (owner != "" || section != "") ? $"  ·  占全队 {sum / whole:0.00%}" : "");
        if (weightColumn != null)
        {
            weightColumn.Visibility = section == "资源区" && showWeight ? Visibility.Visible : Visibility.Collapsed;
            if (!Table.Columns.Any(c => c.Visibility == Visibility.Visible)) Table.Columns[amountColumn].Visibility = Visibility.Visible;
        }
        shareColumn.Header = section != "" ? "区内占比" : owner == "" ? "全队占比" : "个人占比";
        Table.ItemsSource = selected.Select(row =>
        {
            int index = order.GetValueOrDefault(row.Owner, -1);
            return row with { Percent = sum > 0 ? 100 * row.Damage / sum : null,
                Portrait = size > 0 ? avatars?.Get(row.Owner) : null, PortraitSize = size,
                Accent = palette.Character(index), Tint = Bar(index, max > 0 ? (row.Damage ?? 0) / max : 0) };
        }).ToArray();
        var view = CollectionViewSource.GetDefaultView(Table.ItemsSource);
        view.SortDescriptions.Add(new(nameof(SkillRow.Damage), ListSortDirection.Descending));
        Table.Columns[amountColumn].SortDirection = ListSortDirection.Descending;
        empty.Visibility = Table.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
