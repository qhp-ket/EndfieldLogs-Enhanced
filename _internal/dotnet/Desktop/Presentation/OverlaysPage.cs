using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;
using Microsoft.Win32;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class OverlaysPage : Grid
{
    private readonly SettingsStore settings;
    private readonly OverlayManager manager;
    private readonly Action<string> notify;
    private readonly OverlayOrderList entries = new();
    private readonly TextBlock counts = Ui.Text("");
    private readonly Button remove;
    private readonly StackPanel resetPrompt = new() { Visibility = Visibility.Collapsed, Margin = new(14, 8, 12, 4) };
    private readonly DockPanel editorHeader = new();
    private readonly StackPanel fields = new() { Margin = new(14, 7, 14, 5) };
    private readonly OverlayScrollViewer editor = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly ScrollViewer page = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly ColumnDefinition side = new() { Width = new(270) };
    private readonly ColumnDefinition gap = new() { Width = new(14) };
    private readonly ColumnDefinition main = new();
    private readonly GridSplitter divider = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top,
        ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
    private readonly Border details;
    private readonly StackPanel toolbar;
    private bool refreshing, stacked;
    private GridLength listWidth = new(270);

    internal OverlaysPage(SettingsStore settings, OverlayManager manager, Action<string> notify, Action? visionSettings = null)
    {
        this.settings = settings; this.manager = manager; this.notify = notify;
        foreach (var style in new[] { "CompactControls", "SettingsControls", "OverlayControls" })
            Resources.MergedDictionaries.Add(new() { Source = new Uri($"/EndfieldLogs-Enhanced;component/Presentation/{style}.xaml", UriKind.Relative) });

        toolbar = Toolbar(visionSettings);
        remove = Ui.Button("移除选中浮窗", Remove);
        Ui.RemoveIcon(remove);
        remove.Margin = new(8, 0, 0, 0);
        DockPanel listHeader = new();
        DockPanel.SetDock(remove, Dock.Right);
        listHeader.Children.Add(remove);
        var reset = Ui.Button("重置为默认", () => resetPrompt.Visibility =
            resetPrompt.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        Ui.Icon(reset, "M3,4 V10 H9 M3,10 A9,9 0 1 1 5.6,18.4");
        reset.Margin = new(6, 0, 0, 0);
        reset.ToolTip = "重置为默认（整个浮窗列表）";
        DockPanel.SetDock(reset, Dock.Right);
        listHeader.Children.Add(reset);
        var label = Ui.Text("浮窗列表", 15);
        label.FontWeight = FontWeights.SemiBold;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new(0, 0, 10, 0);
        listHeader.Children.Add(label);
        var help = Ui.Text("拖动排序", 12);
        help.Margin = new(0); help.Opacity = .68;
        help.TextWrapping = TextWrapping.NoWrap;
        help.TextTrimming = TextTrimming.CharacterEllipsis;
        help.VerticalAlignment = VerticalAlignment.Center;
        help.ToolTip = "可拖动整行，或按 Alt + ↑ / ↓ 调整顺序。";
        listHeader.Children.Add(help);
        entries.Margin = new(6, 4, 6, 4);
        resetPrompt.Children.Add(Ui.Text("恢复默认浮窗列表？当前列表和各窗设置将被替换，保留全局开关和皮肤文件。"));
        var cancel = Ui.Button("取消", DismissReset);
        var confirm = Ui.Button("确认重置", ResetOverlays, true);
        cancel.Padding = confirm.Padding = new(10, 5, 10, 5);
        resetPrompt.Children.Add(new WrapPanel { Children = { cancel, confirm } });
        DockPanel.SetDock(resetPrompt, Dock.Top);
        var list = Card(listHeader, new DockPanel { Children = { resetPrompt, entries } });
        Unloaded += (_, _) => DismissReset();
        PreviewKeyDown += (_, e) =>
        {
            if (resetPrompt.Visibility != Visibility.Visible || e.Key != System.Windows.Input.Key.Escape) return;
            DismissReset();
            e.Handled = true;
        };
        divider.SetBinding(HeightProperty, new Binding(nameof(ActualHeight)) { Source = list });
        editor.Content = fields;
        details = Card(editorHeader, editor);

        Grid body = new() { Margin = new(0, 8, 8, 10) };
        body.ColumnDefinitions.Add(side); body.ColumnDefinitions.Add(gap); body.ColumnDefinitions.Add(main);
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.RowDefinitions.Add(new());
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        SetColumnSpan(toolbar, 3); body.Children.Add(toolbar);
        SetRow(list, 1); body.Children.Add(list);
        SetColumn(divider, 1); SetRow(divider, 1); body.Children.Add(divider);
        SetColumn(details, 2); SetRow(details, 1); body.Children.Add(details);
        page.Content = body; Children.Add(page);

        entries.SelectionChanged += (_, _) => { if (!refreshing) ShowSelection(); };
        entries.MoveRequested += Move;
        manager.EntriesChanged += Refresh;
        manager.DamageSourceChanged += UpdateDamageSource;
        Refresh();
    }

    private static Border Card(UIElement header, UIElement content)
    {
        Border caption = new() { Child = header, Padding = new(16, 9, 12, 9), BorderThickness = new(0, 0, 0, 1) };
        caption.SetResourceReference(Border.BorderBrushProperty, "PageCardBorder");
        DockPanel.SetDock(caption, Dock.Top);
        return Surface(new DockPanel { Children = { caption, content } });
    }

    private static Border Surface(UIElement content)
    {
        Border card = new() { Child = content, BorderThickness = new(1), CornerRadius = new(7), VerticalAlignment = VerticalAlignment.Top };
        card.SetResourceReference(Border.BorderBrushProperty, "PageCardBorder");
        card.SetResourceReference(BackgroundProperty, "PageCardBackground");
        return card;
    }

    // Wide: each pane has its own viewport. On small screens the page scrolls as one column.
    protected override Size MeasureOverride(Size available)
    {
        var narrow = available.Width < Math.Max(710, 590 + 8 * (double)GetValue(TextBlock.FontSizeProperty));
        if (narrow != stacked)
        {
            if (narrow) listWidth = side.Width;
            stacked = narrow;
            side.Width = stacked ? new(1, GridUnitType.Star) : listWidth;
            gap.Width = new(stacked ? 0 : 14);
            main.Width = stacked ? new(0) : new(1, GridUnitType.Star);
            divider.Visibility = stacked ? Visibility.Collapsed : Visibility.Visible;
            SetColumn(details, stacked ? 0 : 2); SetRow(details, stacked ? 2 : 1);
            details.Margin = new(0, stacked ? 12 : 0, 0, 0);
        }
        side.MinWidth = stacked ? 0 : 210;
        side.MaxWidth = stacked ? double.PositiveInfinity : Math.Max(210, available.Width - 430);
        toolbar.Measure(new(Math.Max(0, available.Width - 8), double.PositiveInfinity));
        var scrollPage = stacked || available.Height < toolbar.DesiredSize.Height + 260;
        page.VerticalScrollBarVisibility = scrollPage ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        editor.VerticalScrollBarVisibility = scrollPage ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        entries.MaxHeight = stacked ? 174 : scrollPage ? 360 : double.PositiveInfinity;
        return base.MeasureOverride(available);
    }

    private StackPanel Toolbar(Action? visionSettings)
    {
        WrapPanel tools = new();
        ContextMenu choices = new();
        foreach (var (type, name, requirement) in new[]
        {
            ("damage", "伤害统计", "抓包或战斗日志"),
            ("combo_skill", "连携 CD", "图像识别"),
            ("ultimate", "终结技充能", "图像识别"),
            ("special_resource", "特殊资源", "图像识别"),
            ("buff_duration", "BUFF 倒计时", "抓包"),
            ("uid_mask", "UID 遮挡", ""),
        })
        {
            MenuItem item = new() { Header = name, InputGestureText = requirement };
            item.Click += (_, _) => Add(type);
            choices.Items.Add(item);
        }
        var add = Ui.Button("添加浮窗  ▾", () => choices.IsOpen = true, true);
        choices.PlacementTarget = add; choices.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        add.ContextMenu = choices;
        tools.Children.Add(add); tools.Children.Add(Ui.Button("导入自定义皮肤…", Import));
        if (visionSettings is not null) tools.Children.Add(Ui.Button("图像识别与队伍…", visionSettings));
        counts.VerticalAlignment = VerticalAlignment.Center; counts.Opacity = .76;
        counts.Margin = new(0, 0, 4, 6);

        WrapPanel bulk = new();
        void BulkButton(string caption, Action command)
        {
            var button = Ui.Button(caption, command);
            button.Margin = new(0, 3, 8, 3);
            bulk.Children.Add(button);
        }
        BulkButton("启用全部", () => SetEnabled(true));
        BulkButton("停用全部", () => SetEnabled(false));
        BulkButton("隐藏／恢复浮窗", manager.ToggleVisible);
        WrapPanel interaction = new() { VerticalAlignment = VerticalAlignment.Center };
        interaction.Children.Add(Toggle("全部锁定位置与大小", settings.Current.LockAllOverlays,
            value => Global(current => current with { LockAllOverlays = value })));
        interaction.Children.Add(Toggle("全部鼠标穿透", settings.Current.ClickThroughAllOverlays,
            value => Global(current => current with { ClickThroughAllOverlays = value })));
        interaction.Children.Add(Toggle("全部隐藏标题栏", settings.Current.HideAllOverlayTitles,
            value => Global(current => current with { HideAllOverlayTitles = value })));
        var global = Surface(new ActionRow(bulk, interaction));
        global.Margin = new(0, 4, 0, 14); global.Padding = new(14, 8, 0, 8);
        return new() { Children = { new ActionRow(tools, counts), global } };
    }

    private void Refresh() => Refresh(entries.SelectedId);

    private void Refresh(string? selectId)
    {
        var changed = entries.SelectedId != selectId;
        RefreshList(selectId);
        ShowSelection(changed);
    }

    private void RefreshList(string? selectId)
    {
        var rows = settings.Current.Overlays;
        refreshing = true;
        try { entries.Refresh(rows, selectId); }
        finally { refreshing = false; }
        counts.Text = $"共 {rows.Count} 项 · 已启用 {rows.Count(row => row.Enabled)} 项 · 显示中 {rows.Count(row => row.Enabled && !row.Hidden)} 项";
        UpdateRemoveButton();
    }

    private void UpdateRemoveButton()
    {
        var row = settings.Current.Overlays.FirstOrDefault(item => item.Id == entries.SelectedId);
        remove.IsEnabled = row != null;
        remove.ToolTip = row == null ? "移除选中浮窗" : $"移除浮窗「{row.Name}」，保留皮肤文件。";
    }

    private void ShowSelection(bool scrollToTop = true)
    {
        UpdateRemoveButton();
        if (scrollToTop) { DismissReset(); editor.ScrollToTop(); }
        BuildFields(settings.Current.Overlays.FirstOrDefault(row => row.Id == entries.SelectedId));
    }

    private void Global(Func<ApplicationSettings, ApplicationSettings> change) => Guard(() =>
    {
        settings.Update(change); manager.Sync(); ShowSelection(false);
    });

    private void SetEnabled(bool enabled) => Guard(() =>
    {
        settings.Update(current => current with { Overlays = current.Overlays.Select(entry => entry with { Enabled = enabled }).ToArray() });
        manager.Sync(); Refresh();
    });

    private void Guard(Action action) { try { action(); } catch (Exception error) { notify(error.Message); } }

    private void Add(string type) => Guard(() => Append(SettingsCodec.NewBuiltin(type)));

    private void Append(OverlaySettings entry)
    {
        settings.Update(current => current with { Overlays = [.. current.Overlays, entry] });
        manager.Sync();
        Refresh(entry.Id);
    }

    private void Import() => Guard(() =>
    {
        OpenFileDialog dialog = new() { Title = "导入自定义皮肤…", Filter = "自定义皮肤 (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        Append(SettingsCodec.NewCustom(NativeSkins.Read(dialog.FileName)));
    });

    private void Move(string id, int target) => Guard(() =>
    {
        var rows = settings.Current.Overlays.ToList();
        var source = rows.FindIndex(row => row.Id == id);
        if (source < 0 || target < 0 || target >= rows.Count || target == source) return;
        var moved = rows[source];
        rows.RemoveAt(source);
        rows.Insert(target, moved);
        settings.Update(current => current with { Overlays = rows });
        RefreshList(id);
    });

    private void DismissReset() => resetPrompt.Visibility = Visibility.Collapsed;

    private void ResetOverlays() => Guard(() =>
    {
        settings.ResetOverlays();
        expanded.Clear();
        manager.Sync();
        Refresh(settings.Current.Overlays[0].Id);
    });

    private void Remove() => Guard(() =>
    {
        if (entries.SelectedId is not { } id) return;
        var index = entries.SelectedIndex;
        var remaining = settings.Current.Overlays.Where(row => row.Id != id).ToArray();
        settings.Update(current => current with { Overlays = remaining,
            OverlayRestoreIds = current.OverlayRestoreIds.Where(key => key != id).ToArray() });
        expanded.RemoveWhere(setting => setting.Id == id);
        manager.Sync();
        Refresh(remaining.Length > 0 ? remaining[Math.Min(index, remaining.Length - 1)].Id : null);
    });

    private void Change(string id, Func<OverlaySettings, OverlaySettings> update, bool rebuild = false) => Guard(() =>
    {
        manager.Update(id, update);
        if (rebuild) Refresh();
        else
        {
            RefreshList(entries.SelectedId);
            UpdateSummary();
        }
    });
}
