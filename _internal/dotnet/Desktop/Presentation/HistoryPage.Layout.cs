using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class HistoryPage
{
    private readonly TextBlock fileName = Ui.Text("");

    private static readonly Brush ActiveSourceBorder = new SolidColorBrush(Color.FromRgb(0, 151, 183));
    private static readonly Brush ActiveSourceFill = new SolidColorBrush(Color.FromArgb(44, 0, 151, 183));
    private static void SetSourceActive(Button button, bool active)
    {
        if (active == ReferenceEquals(button.Background, ActiveSourceFill)) return;
        if (active)
        {
            button.Background = ActiveSourceFill;
            button.BorderBrush = ActiveSourceBorder;
            button.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.BorderBrushProperty);
            button.ClearValue(Control.FontWeightProperty);
        }
    }

    private void BuildLayout(Button refresh, Button all, Button folder, Button axis)
    {
        StackPanel body = new() { Margin = new(0, 8, 8, 8) };
        analysisButton.FontWeight = FontWeights.SemiBold;
        analysisButton.Padding = new(22, 7, 22, 7);
        analysisButton.Margin = new(0, 0, 16, 6);
        sourceState.VerticalAlignment = VerticalAlignment.Center;
        sourceState.TextWrapping = TextWrapping.NoWrap;
        sourceState.TextTrimming = TextTrimming.CharacterEllipsis;
        sourceState.Opacity = .85;
        var displayLabel = Ui.Text("伤害浮窗当前显示：");
        displayLabel.VerticalAlignment = VerticalAlignment.Center;
        displayLabel.Margin = new(0, 0, 2, 6);
        var primary = new ActionRow(analysisButton, Group(displayLabel, Group(loadButton, liveButton), sourceState))
            { Margin = new(0, 14, 0, 6) };
        body.Children.Add(summary);
        body.Children.Add(primary);

        var title = Ui.Text("记录列表", 15);
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new(0, 0, 14, 6);
        title.VerticalAlignment = state.VerticalAlignment = VerticalAlignment.Center;
        state.Opacity = .78;
        state.Margin = new(0, 0, 12, 6);
        var files = new ActionRow(Group(title, state), Group(importButton, exportButton, axis));
        var display = new ComboBox
        {
            ItemsSource = new[] { "简略信息", "详细表格" }, SelectedIndex = 0, MinWidth = 106, MinHeight = 32,
            Margin = new(0, 0, 8, 6), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "详细表格支持调整列宽、数值排序和列选择复制"
        };
        display.SelectionChanged += (_, _) => table.SetRecordLayout(display.SelectedIndex == 0);
        AutomationProperties.SetName(display, "记录显示方式");

        Icon(folder, "M2,6 L2,4 9,4 11,7 21,7 21,10 M2,6 L2,20 19,20 22,10 5,10 2,20");
        Icon(renameButton, "M4,16 L16,4 Q18,2 20,4 Q22,6 20,8 L8,20 3,21 Z M14,6 L18,10");
        Icon(removeButton, "M3,6 H21 M9,6 V3 H15 V6 M5,6 L6,20 Q6,21 7,21 H17 Q18,21 18,20 L19,6 M10,10 V17 M14,10 V17");
        fileName.TextWrapping = TextWrapping.NoWrap;
        fileName.TextTrimming = TextTrimming.CharacterEllipsis;
        fileName.VerticalAlignment = VerticalAlignment.Center;
        fileName.HorizontalAlignment = HorizontalAlignment.Right;
        fileName.Margin = new(6, 0, 12, 6);
        fileName.Opacity = .76;
        fileName.MaxWidth = 360;
        DockPanel fileTools = new();
        var icons = Group(folder, renameButton, removeButton);
        SetDock(icons, Dock.Right);
        fileTools.Children.Add(icons);
        fileTools.Children.Add(fileName);
        var tools = new ActionRow(Group(display, refresh, all), fileTools);
        var toolbar = new Border { Child = tools, Padding = new(14, 8, 6, 2), BorderThickness = new(0, 1, 0, 0) };
        toolbar.SetResourceReference(Border.BorderBrushProperty, "PageCardBorder");
        files.Margin = new(16, 10, 6, 4);
        StackPanel listHeader = new() { Children = { files, toolbar } };
        DockPanel records = new();
        SetDock(listHeader, Dock.Top);
        records.Children.Add(listHeader);
        records.Children.Add(table);
        Border card = new() { Child = records, CornerRadius = new(6), BorderThickness = new(1) };
        card.SetResourceReference(Border.BorderBrushProperty, "PageCardBorder");
        card.SetResourceReference(BackgroundProperty, "PageCardBackground");
        body.Children.Add(card);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Children.Add(scroll);

        // 支持虚拟化，列表使用剩余高度。窄窗口与大字号下允许整页滚动。
        table.Height = 200;
        void FitList(object sender, SizeChangedEventArgs args)
        {
            var remaining = scroll.ActualHeight - body.Margin.Top - body.Margin.Bottom
                - summary.ActualHeight - primary.Margin.Top - primary.ActualHeight - primary.Margin.Bottom
                - card.BorderThickness.Top - card.BorderThickness.Bottom - listHeader.ActualHeight;
            table.Height = Math.Max(200, Math.Floor(remaining));
        }
        scroll.SizeChanged += FitList;
        primary.SizeChanged += FitList;
        summary.SizeChanged += FitList;
        listHeader.SizeChanged += FitList;
    }

    private static WrapPanel Group(params UIElement[] elements)
    {
        WrapPanel group = new() { VerticalAlignment = VerticalAlignment.Center };
        foreach (var element in elements) group.Children.Add(element);
        return group;
    }

    private static void Icon(Button button, string shape)
    {
        AutomationProperties.SetName(button, (string)button.Content);
        button.Padding = new(7, 6, 7, 6);
        button.Margin = new(0, 0, 6, 6);
        FrameworkElementFactory glyph = new(typeof(System.Windows.Shapes.Path));
        glyph.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(shape));
        glyph.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.6);
        glyph.SetValue(System.Windows.Shapes.Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        glyph.SetValue(System.Windows.Shapes.Shape.StretchProperty, Stretch.Uniform);
        glyph.SetValue(WidthProperty, 17d);
        glyph.SetValue(HeightProperty, 17d);
        glyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new Binding(nameof(Button.Foreground))
            { RelativeSource = new(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        button.ContentTemplate = new() { VisualTree = glyph };
    }

    // 两组操作优先靠两端排列。空间不足时整组换行，再允许组内按钮换行。
    private sealed class ActionRow : Panel
    {
        private readonly UIElement left, right;
        private bool stacked;
        internal ActionRow(UIElement left, UIElement right)
        {
            this.left = left; this.right = right;
            Children.Add(left); Children.Add(right);
        }
        protected override Size MeasureOverride(Size available)
        {
            left.Measure(available);
            right.Measure(available);
            var a = left.DesiredSize; var b = right.DesiredSize;
            stacked = a.Width + b.Width + 8 > available.Width;
            return stacked ? new(Math.Max(a.Width, b.Width), a.Height + b.Height)
                : new(a.Width + b.Width + 8, Math.Max(a.Height, b.Height));
        }

        protected override Size ArrangeOverride(Size size)
        {
            var a = left.DesiredSize; var b = right.DesiredSize;
            left.Arrange(new Rect(0, 0, a.Width, stacked ? a.Height : size.Height));
            right.Arrange(new Rect(stacked ? 0 : size.Width - b.Width, stacked ? a.Height : 0,
                b.Width, stacked ? b.Height : size.Height));
            return size;
        }
    }

    private static void Invoke(Button button)
    {
        if (button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private void BindRecordCommands(Button folder)
    {
        table.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.F2 || Keyboard.Modifiers != ModifierKeys.None || !renameButton.IsEnabled) return;
            e.Handled = true;
            Invoke(renameButton);
        };
        ContextMenu menu = new();
        foreach (var button in new[] { analysisButton, loadButton, exportButton, folder, renameButton, removeButton })
        {
            if (button == exportButton || button == removeButton) menu.Items.Add(new Separator());
            var item = new MenuItem { Header = button == loadButton ? "在伤害浮窗显示选中记录" : button.Content, InputGestureText = button == renameButton ? "F2" : "" };
            item.SetBinding(IsEnabledProperty, new Binding(nameof(IsEnabled)) { Source = button });
            item.Click += (_, _) => Invoke(button);
            menu.Items.Add(item);
        }
        table.ContextMenu = menu;
        table.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject target &&
                ItemsControl.ContainerFromElement(table, target) is ListViewItem { IsSelected: false } row)
                table.SelectedItem = row.Content;
        };
        table.ContextMenuOpening += (_, e) =>
        {
            if (table.SelectedItems.Count == 0 || (e.CursorLeft >= 0 && e.OriginalSource is DependencyObject target &&
                ItemsControl.ContainerFromElement(table, target) is not ListViewItem))
                e.Handled = true;
        };
    }
}
