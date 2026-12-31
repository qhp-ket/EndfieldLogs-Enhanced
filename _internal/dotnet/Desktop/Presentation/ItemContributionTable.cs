using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal enum ItemColumn { Name, Direct, Support, Total, Fraction }

internal sealed class ItemTableOrder
{
    internal ItemColumn Column { get; private set; } = ItemColumn.Fraction;
    internal bool Ascending { get; private set; }

    internal void Select(ItemColumn column)
    {
        Ascending = column == Column ? !Ascending : column == ItemColumn.Name;
        Column = column;
    }

    internal IEnumerable<ItemContributionRow> Sort(IEnumerable<ItemContributionRow> rows)
    {
        if (Column == ItemColumn.Name)
            return Ascending ? rows.OrderBy(r => r.Name, StringComparer.CurrentCulture)
                : rows.OrderByDescending(r => r.Name, StringComparer.CurrentCulture);
        double Value(ItemContributionRow row) => Column switch
        {
            ItemColumn.Direct => row.Direct,
            ItemColumn.Support => row.Support,
            ItemColumn.Total => row.Total,
            _ => row.Fraction
        };
        // Stable ties keep the initial total/name order, including equal zeroes.
        return Ascending ? rows.OrderBy(Value) : rows.OrderByDescending(Value);
    }
}

// The operator page and a single hit use the same column order and denominator.
// Group totals are shown once. Multiple pieces with the same stat have one row.
internal sealed class ItemContributionTable : Grid
{
    internal static StackPanel Shares(ItemContributionDetails details, ContributionSummary summary, bool dark, double scale,
        ItemTableOrder? order = null)
    {
        order ??= new();
        // Refresh only the current contributors. The saved order never retains an old view.
        List<Action> refresh = [];
        StackPanel body = new() { Margin = new(2, 0, 8, 6) };
        if (summary.Contributions.Count == 0) body.Children.Add(Ui.Text("当前范围内没有分配证据。"));
        foreach (var share in summary.Contributions)
        {
            string split = share.Sources is { } source
                ? $"直伤区 {source.Attacker:N2}    拐力区 {source.Support:N2}" +
                    (source.Resource is { } resource ? $"    资源区 {resource:N2}" : "")
                : "分区未知";
            var label = Ui.Text($"{share.Name}    rDMG {share.Value:N2}  ({share.Percent:N2}%)      {split}");
            label.FontSize = 13 * scale;
            label.Margin = new(8, 5, 8, 5);
            label.FontWeight = FontWeights.SemiBold;
            Border header = new() { Child = label, Margin = new(0, 2, 0, 0), CornerRadius = new(3) };
            header.SetResourceReference(BackgroundProperty, "PageCardBackground");
            body.Children.Add(header);
            var items = details.ForShare(share);
            if (items.Count != 0) body.Children.Add(new ItemContributionTable(items, dark, scale, order, refresh) { Margin = new(0, 0, 0, 8) });
        }
        return body;
    }

    internal ItemContributionTable(IReadOnlyList<ItemContributionRow> rows, bool dark, double scale,
        ItemTableOrder order, List<Action>? linked = null)
    {
        bool compact = linked != null;
        MinWidth = 710 * scale;
        ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        foreach (var width in new[] { 108, 108, 108, 86 })
            ColumnDefinitions.Add(new() { Width = new(width * scale) });
        if (rows.Count == 0)
        {
            var empty = Label("没有可核实的武器或装备贡献。", 0, 0);
            SetColumnSpan(empty, 5);
            empty.Opacity = .75;
            return;
        }

        RowDefinitions.Add(new() { Height = GridLength.Auto });
        var titles = new[] { "词条与效果", "直伤区", "拐力区", "合计", "占个人" };
        var headers = new Button[titles.Length];
        foreach (var column in Enum.GetValues<ItemColumn>())
        {
            int i = (int)column;
            var header = headers[i] = new Button
            {
                Tag = column, FontSize = 13 * scale,
                HorizontalContentAlignment = column == ItemColumn.Name ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                Padding = new(10, compact ? 3 : 5, 10, compact ? 3 : 5)
            };
            header.SetResourceReference(StyleProperty, "ItemColumnHeader");
            header.Click += (_, _) =>
            {
                order.Select(column);
                if (linked == null) Refresh();
                else foreach (var redraw in linked) redraw();
            };
            SetColumn(header, i);
            Children.Add(header);
        }
        linked?.Add(Refresh);
        Refresh();

        void Refresh()
        {
            for (var i = 0; i < headers.Length; i++)
            {
                var active = (int)order.Column == i;
                var arrow = active ? order.Ascending ? "▲" : "▼" : "";
                var title = titles[i];
                headers[i].Content = !active ? title : i == 0 ? $"{title}  {arrow}" : $"{arrow}  {title}";
                headers[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                var next = active ? !order.Ascending : i == 0;
                var tip = i == (int)ItemColumn.Fraction ? "占该干员在当前范围内 rDMG 的比例。 " : "";
                headers[i].ToolTip = tip + $"点击按{title}在组内{(next ? "升序" : "降序")}排列";
            }
            // Keep the header controls and keyboard focus; the ledger stays untouched.
            if (Children.Count > headers.Length) Children.RemoveRange(headers.Length, Children.Count - headers.Length);
            if (RowDefinitions.Count > 1) RowDefinitions.RemoveRange(1, RowDefinitions.Count - 1);
            foreach (var group in rows.GroupBy(row => row.Category))
            {
                var (title, accent) = group.Key switch
                {
                    ItemCategory.Weapon => ("武器", dark ? Brushes.Goldenrod : Brushes.DarkGoldenrod),
                    ItemCategory.Equipment => ("装备属性", dark ? Brushes.MediumPurple : Brushes.SlateBlue),
                    _ => ("套装效果", dark ? Brushes.MediumTurquoise : Brushes.Teal)
                };
                bool single = compact && group.Count() == 1;
                if (!single)
                    Row(new(group.Key, title, group.Sum(row => row.Direct), group.Sum(row => row.Support),
                        group.Sum(row => row.Fraction)), accent);
                foreach (var part in order.Sort(group)) Row(part, single ? accent : null, single);
            }
        }

        void Row(ItemContributionRow item, SolidColorBrush? accent, bool single = false)
        {
            var row = RowDefinitions.Count;
            RowDefinitions.Add(new() { Height = GridLength.Auto });
            bool subtotal = accent != null && !single;
            if (accent != null)
            {
                var color = accent.Color;
                color.A = dark ? (byte)34 : (byte)24;
                Border stripe = new() { BorderBrush = accent, BorderThickness = new(3, 0, 0, 0),
                    Background = subtotal ? new SolidColorBrush(color) : null, Margin = new(0, 2, 0, 0) };
                SetColumnSpan(stripe, 5);
                SetRow(stripe, row);
                Children.Add(stripe);
            }
            var name = Label(item.Name, row, 0, subtotal);
            if (!subtotal)
            {
                name.Tag = item;
                name.Margin = new(20, compact ? 2 : 4, 6, compact ? 2 : 4);
            }
            name.ToolTip = $"{item.Name}  ·  rDMG {item.Total:N4}";
            var values = new[] { item.Direct, item.Support, item.Total, item.Fraction };
            for (int col = 1; col <= values.Length; col++)
            {
                var value = values[col - 1];
                var label = Label(value == 0 ? "—" : col == 4 ? value < .0001 ? "<0.01%" : $"{value:P2}"
                    : value < .01 ? "<0.01" : $"{value:N2}", row, col, subtotal || col == 3);
                label.ToolTip = col == 4 ? $"{value:P4}" : $"{value:N4}";
                if (value == 0) label.Opacity = .50;
            }
        }

        TextBlock Label(string text, int row, int column, bool bold = false)
        {
            var label = Ui.Text(text);
            label.Margin = new(10, compact ? 2 : 4, 10, compact ? 2 : 4);
            label.FontSize = 13 * scale;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SetResourceReference(TextBlock.ForegroundProperty, "PageForeground");
            if (bold) label.FontWeight = FontWeights.SemiBold;
            if (column != 0)
            {
                label.TextAlignment = TextAlignment.Right;
                label.TextWrapping = TextWrapping.NoWrap;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
            }
            SetColumn(label, column);
            SetRow(label, row);
            Children.Add(label);
            return label;
        }
    }
}
