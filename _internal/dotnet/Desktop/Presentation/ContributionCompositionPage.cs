using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class ContributionCompositionPage : DockPanel
{
    internal ItemContributionDetails Details { get; }
    private readonly WrapPanel selector = new() { Margin = new(4, 5, 4, 0) };
    private readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ItemTableOrder itemOrder = new();
    private bool isDark;
    private int font = 100;
    internal int SelectedSlot { get; private set; } = -1;
    internal double ScrollableWidth => scroll.ScrollableWidth;
    internal IReadOnlyList<OperatorComposition> Operators { get; }

    internal ContributionCompositionPage(EvidenceObject snapshot, ResourceFiles? resources = null)
    {
        Details = new(snapshot, resources);
        Operators = ContributionComposition.Build(snapshot);
        SetDock(selector, Dock.Top);
        Children.Add(selector);
        Children.Add(scroll);
    }

    internal void SelectOperator(int slot)
    {
        if (SelectedSlot == slot || slot != -1 && !Operators.Any(actor => actor.Slot == slot)) return;
        SelectedSlot = slot;
        ApplyAppearance(isDark, font);
        scroll.ScrollToHome();
    }

    internal void ApplyAppearance(bool dark, int fontPercent)
    {
        isDark = dark;
        font = fontPercent;
        var palette = new BattlePalette(dark);
        var scale = fontPercent / 100d;
        Brush[] colors = [dark ? Brushes.LightSteelBlue : Brushes.SlateGray,
            dark ? Brushes.Goldenrod : Brushes.DarkGoldenrod, dark ? Brushes.MediumPurple : Brushes.SlateBlue];
        var track = new SolidColorBrush(Color.FromArgb(32, 128, 128, 128));
        selector.Children.Clear();
        StackPanel body = new() { Margin = new(4, 6, 8, 8), MinWidth = 777 * scale };
        scroll.Content = body;
        if (!Operators.Any(actor => actor.Total != null))
        {
            body.Children.Add(Ui.Text("当前记录缺少贡献分区数据。"));
            return;
        }

        AddSelector("全队总览", -1);
        foreach (var actor in Operators.OrderBy(actor => actor.Slot)) AddSelector(actor.Name, actor.Slot);
        void AddSelector(string title, int slot)
        {
            var active = SelectedSlot == slot;
            var button = Ui.Button(title, () => SelectOperator(slot), active);
            button.FontSize = 13 * scale;
            button.Margin = new(0, 1, 6, 3);
            button.Padding = new(12, 4, 12, 4);
            button.MinHeight = 28 * scale;
            button.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            button.ToolTip = slot < 0 ? "对比全队各干员的贡献构成" : $"查看{title}的武器词条、装备属性与套装效果";
            if (slot >= 0)
            {
                StackPanel label = new() { Orientation = Orientation.Horizontal };
                label.Children.Add(new Border { Width = 9 * scale, Height = 9 * scale, CornerRadius = new(2),
                    Background = palette.Character(slot), Margin = new(0, 0, 6, 0) });
                label.Children.Add(new TextBlock { Text = title });
                button.Content = label;
                System.Windows.Automation.AutomationProperties.SetName(button, title);
            }
            selector.Children.Add(button);
        }

        var maximum = Operators.Max(actor => actor.Amount);
        var header = Columns();
        header.Margin = new(1, 0, 1, 3);
        Put(header, Label("干员 / 占全队", muted: true), 0);
        Put(header, Label("个人合计", muted: true, right: true), 1);
        Put(header, Label("分区 / 占个人", muted: true), 2);
        Put(header, Label("rDMG", muted: true, right: true), 3);
        Grid ruler = new();
        ruler.Children.Add(Label("0", muted: true));
        ruler.Children.Add(Label($"{maximum:N0}", muted: true, right: true));
        Put(header, ruler, 4);
        string[] names = ["自身", "武器", "装备"];
        for (int i = 0; i < names.Length; i++)
            Put(header, Key(names[i], i), 5 + i);
        body.Children.Add(header);

        foreach (var actor in Operators)
        {
            if (SelectedSlot >= 0 && SelectedSlot != actor.Slot) continue;
            var accent = palette.Character(actor.Slot);
            var group = Columns();
            var title = Label(actor.Name, bold: true, size: 15);
            title.Foreground = accent;
            StackPanel info = new() { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(title);
            info.Children.Add(Label($"{actor.Fraction:P1}"));
            var badge = new Border
            {
                BorderBrush = accent, BorderThickness = new(4, 0, 0, 0), Background = palette.Tint(actor.Slot),
                Child = info, ToolTip = $"{actor.Name}   rDMG {actor.Amount:N2}"
            };
            Put(group, badge, 0);
            Grid.SetRowSpan(badge, actor.Zones.Count + 1);
            StackPanel totals = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 4, 0, 4) };
            if (actor.Total == null) totals.Children.Add(Label($"{actor.Amount:N0}", bold: true, right: true));
            Put(group, totals, 1);
            Grid.SetRowSpan(totals, actor.Zones.Count + 1);
            if (actor.Total is { } total)
            {
                for (int i = 0; i < total.Parts.Count; i++)
                {
                    var value = Key(total.Parts[i].Name, i, total.Parts[i].Amount);
                    value.ToolTip = Tip(total, total.Parts[i]);
                    totals.Children.Add(value);
                }
                AddRow(total, 0);
                for (int i = 0; i < actor.Zones.Count; i++) AddRow(actor.Zones[i], i + 1);
            }
            else Put(group, Label(actor.Amount == 0 ? "暂无贡献" : "分区未知", muted: true), 2);
            Border panel = new() { Child = group, Margin = new(0, 2, 0, 5), BorderThickness = new(1), CornerRadius = new(4) };
            panel.SetResourceReference(BackgroundProperty, "PageCardBackground");
            panel.SetResourceReference(Border.BorderBrushProperty, "PageCardBorder");
            body.Children.Add(panel);

            string Tip(ContributionZone zone, ContributionPart part)
            {
                var tip = $"{actor.Name} · {zone.Name} · {part.Name}  {part.Amount:N2}  ({part.Fraction:P2})";
                if (part.Name == "装备") tip += $"\n装备词条  {zone.Items.Equipment:N2}\n套装效果  {zone.Items.Suit:N2}";
                return tip;
            }

            void AddRow(ContributionZone zone, int row)
            {
                group.RowDefinitions.Add(new() { MinHeight = 32 * scale });
                if (row == 0)
                {
                    var tint = new Border { Background = palette.Tint(actor.Slot) };
                    Grid.SetColumnSpan(tint, 6);
                    Put(group, tint, 2);
                }
                Put(group, Label(row == 0 ? "全部分区" : $"{zone.Name}  {zone.Fraction:P1}", bold: row == 0), 2, row);
                var amount = Label($"{zone.Amount:N0}", bold: row == 0, right: true);
                amount.ToolTip = $"{actor.Name} · {zone.Name}  {zone.Amount:N2}";
                Put(group, amount, 3, row);
                Grid bar = new() { Height = (row == 0 ? 17 : 12) * scale, Background = track, Margin = new(8, 0, 8, 0),
                    ToolTip = amount.ToolTip, Tag = zone, ClipToBounds = true };
                for (int i = 0; i < zone.Parts.Count; i++)
                {
                    var part = zone.Parts[i];
                    var tip = Tip(zone, part);
                    bar.ColumnDefinitions.Add(new() { Width = new(part.Amount, GridUnitType.Star) });
                    Put(bar, new Border { Background = colors[i], ToolTip = tip }, i);
                    var label = Label($"{part.Fraction:P1}", right: true, bold: row == 0);
                    if (part.Amount == 0) label.Opacity = .55;
                    label.ToolTip = tip;
                    Put(group, label, 5 + i, row);
                }
                bar.ColumnDefinitions.Add(new() { Width = new(Math.Max(0, maximum - zone.Amount), GridUnitType.Star) });
                Put(group, bar, 4, row);
            }
        }
        if (SelectedSlot >= 0)
        {
            var parts = Details.ForOperator(SelectedSlot);
            body.Children.Add(new ItemContributionTable(parts, dark, scale, itemOrder) { Margin = new(1, 8, 1, 0) });
        }
        else body.Children.Add(Label("各行使用统一标尺，右侧为各来源占该行的比例。选择上方干员查看武器词条、装备属性与套装效果。", muted: true, size: 12));

        Grid Key(string text, int index, double? value = null)
        {
            Grid key = new() { Margin = new(8, 2, 8, 2) };
            key.ColumnDefinitions.Add(new() { Width = value.HasValue ? GridLength.Auto : new(1, GridUnitType.Star) });
            key.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            StackPanel name = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            name.Children.Add(new Border { Width = 9 * scale, Height = 9 * scale, CornerRadius = new(2), Background = colors[index] });
            var label = Label(text);
            label.Margin = new(4, 0, 0, 0);
            name.Children.Add(label);
            Put(key, name, 0);
            if (value.HasValue)
            {
                key.ColumnDefinitions[1].Width = new(1, GridUnitType.Star);
                var number = Label($"{value:N0}", right: true);
                number.Margin = new(3, 0, 0, 0);
                Put(key, number, 1);
            }
            return key;
        }

        Grid Columns()
        {
            Grid grid = new();
            foreach (int width in new[] { 109, 132, 115, 94, 0, 69, 69, 69 })
                grid.ColumnDefinitions.Add(new() { Width = width > 0 ? new(width * scale) : new(1, GridUnitType.Star) });
            return grid;
        }

        TextBlock Label(string text, bool muted = false, bool bold = false, double size = 13, bool right = false)
        {
            var label = Ui.Text(text);
            label.FontSize = size * scale;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextAlignment = right ? TextAlignment.Right : TextAlignment.Left;
            label.Margin = new(8, 1, 8, 1);
            label.Opacity = muted ? .78 : 1;
            label.FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal;
            return label;
        }
    }

    private static void Put(Grid grid, UIElement element, int column, int row = 0)
    {
        Grid.SetColumn(element, column);
        Grid.SetRow(element, row);
        grid.Children.Add(element);
    }
}
