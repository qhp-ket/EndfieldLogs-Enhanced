using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class HistoryPage
{
    private readonly TextBlock fileName = Ui.Text("");

    private void BuildLayout(Button refresh, Button all, Button folder, Button axis)
    {
        StackPanel body = new() { Margin = new(0, 8, 8, 8) };
        analysisButton.FontWeight = FontWeights.SemiBold;
        analysisButton.Padding = loadButton.Padding = new(18, 5, 18, 5);
        analysisButton.Margin = loadButton.Margin = new(0, 0, 16, 6);
        foreach (var button in new[] { loadButton, liveButton })
            button.SetBinding(HeightProperty, new Binding(nameof(ActualHeight)) { Source = analysisButton });
        loadButton.SetBinding(WidthProperty, new Binding(nameof(ActualWidth)) { Source = analysisButton });
        var options = Ui.Text("本次加载选项：");
        options.VerticalAlignment = sourceState.VerticalAlignment = VerticalAlignment.Center;
        options.Margin = new(0, 0, 4, 6);
        sourceState.Margin = new(8, 0, 0, 6);
        sourceState.TextWrapping = TextWrapping.NoWrap;
        sourceState.TextTrimming = TextTrimming.CharacterEllipsis;
        sourceState.Opacity = .85;
        var overlayActions = Group(loadButton, liveButton, sourceState);
        overlayActions.Margin = new(0, 6, 0, 0);
        var primary = new StackPanel
        {
            UseLayoutRounding = true, Margin = new(0, 12, 0, 6),
            Children =
            {
                Group(analysisButton, Group(options, resourceDetails), supportDetails, selfDetails),
                overlayActions
            }
        };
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

        Ui.Icon(folder, "M2,6 L2,4 9,4 11,7 21,7 21,10 M2,6 L2,20 19,20 22,10 5,10 2,20");
        Ui.EditIcon(renameButton);
        Ui.RemoveIcon(removeButton);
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
        files.Margin = new(16, 8, 6, 2);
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
            var item = new MenuItem { Header = button.Content, InputGestureText = button == renameButton ? "F2" : "" };
            if (button == removeButton) item.SetBinding(Control.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = button });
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
