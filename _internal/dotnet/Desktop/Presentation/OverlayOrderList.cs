using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EndfieldLogs.Desktop.Windows;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Desktop.Presentation;

/// <summary>A local reorder gesture. Keep the real order unchanged until the user drops a row.</summary>
internal sealed class OverlayOrderList : ListBox
{
    private sealed record Row(string Id, string Name, string Status)
    {
        public string Description => $"{Name} · {Status}";
    }

    private readonly ReorderCursor reorderCursor = new();
    private readonly DispatcherTimer scroll = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private ListBoxItem? marker;
    private Point start;
    private int source = -1;
    private bool dragging;
    internal event Action<string, int>? MoveRequested;
    internal string? SelectedId => (SelectedItem as Row)?.Id;

    internal OverlayOrderList()
    {
        SetResourceReference(StyleProperty, "OverlayList");
        AutomationProperties.SetName(this, "浮窗列表");
        AutomationProperties.SetHelpText(this, "拖动条目排序，也可按 Alt 加上下方向键。");
        scroll.Tick += (_, _) => ScrollAtEdge();
        Unloaded += (_, _) => CancelDrag();
    }

    internal void Refresh(IReadOnlyList<OverlaySettings> entries, string? selectId)
    {
        var rows = entries.Select(entry => new Row(entry.Id, entry.Name,
            !entry.Enabled ? "已停用" : entry.Hidden ? "已隐藏" : "显示中")).ToArray();
        if (ItemsSource is not Row[] old || !old.SequenceEqual(rows))
        {
            CancelDrag();
            ItemsSource = rows;
        }
        else if (SelectedId == selectId) return;
        var index = Array.FindIndex(rows, row => row.Id == selectId);
        SelectedIndex = index >= 0 ? index : rows.Length == 0 ? -1 : 0;
        if (SelectedItem != null) ScrollIntoView(SelectedItem);
    }

    protected override void OnQueryCursor(QueryCursorEventArgs e)
    {
        base.OnQueryCursor(e);
        if (!dragging) return;
        e.Cursor = reorderCursor.Get(VisualTreeHelper.GetDpi(this));
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (e.Handled || e.OriginalSource is not DependencyObject hit ||
            ContainerFromElement(this, hit) is not ListBoxItem item) return;
        e.Handled = true;
        var index = ItemContainerGenerator.IndexFromContainer(item);
        item.Focus();
        SelectedIndex = index;
        if (Items.Count < 2 || !CaptureMouse()) return;
        BeginDrag(e.GetPosition(this));
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (source < 0) return;
        if (e.LeftButton != MouseButtonState.Pressed) { CancelDrag(); return; }
        e.Handled = true;
        DragTo(e.GetPosition(this));
    }

    internal void BeginDrag(Point point)
    {
        start = point;
        source = SelectedIndex;
    }

    internal void DragTo(Point point)
    {
        if (source < 0) return;
        if (!dragging)
        {
            if (Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragging = true;
            if (IsMouseCaptured) Mouse.UpdateCursor();
        }
        ShowTarget(point);
    }

    // Measure actual row boundaries, including variable font sizes and partially scrolled rows.
    private int DropIndex(Point point)
    {
        if (source != SelectedIndex || !new Rect(RenderSize).Contains(point)) return -1;
        var slot = 0;
        for (; slot < Items.Count; slot++)
            if (ItemContainerGenerator.ContainerFromIndex(slot) is ListBoxItem row &&
                point.Y < row.TranslatePoint(new(0, row.ActualHeight / 2), this).Y) break;
        return slot > source ? slot - 1 : slot;
    }

    private void ShowTarget(Point point)
    {
        var index = DropIndex(point);
        var next = index < 0 || index == source ? null : ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem;
        if (marker != next)
        {
            marker?.ClearValue(TagProperty);
            marker = next;
            if (marker != null) marker.Tag = index < source ? "before" : "after";
        }
        scroll.IsEnabled = index >= 0 && IsMouseCaptured && Template.FindName("EntriesScroll", this) is ScrollViewer pane &&
            (point.Y < 24 && pane.VerticalOffset > 0 || point.Y > ActualHeight - 24 && pane.VerticalOffset < pane.ScrollableHeight);
    }

    private void ScrollAtEdge()
    {
        var point = Mouse.GetPosition(this);
        if (!IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed) { CancelDrag(); return; }
        if (Template.FindName("EntriesScroll", this) is ScrollViewer pane && new Rect(RenderSize).Contains(point))
        {
            if (point.Y < 24) pane.LineUp();
            else if (point.Y > ActualHeight - 24) pane.LineDown();
        }
        ShowTarget(point);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (source < 0) return;
        e.Handled = true;
        EndDrag(e.GetPosition(this));
    }

    internal void EndDrag(Point point)
    {
        var target = dragging ? DropIndex(point) : -1;
        CancelDrag();
        MoveSelection(target);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (source >= 0 && !IsMouseCaptured) CancelDrag();
    }

    private void CancelDrag()
    {
        scroll.Stop();
        marker?.ClearValue(TagProperty);
        marker = null;
        source = -1;
        dragging = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
            if (IsMouseOver) Mouse.UpdateCursor();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (source >= 0)
        {
            if (key == Key.Escape) CancelDrag();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down)
        {
            MoveSelection(SelectedIndex + (key == Key.Up ? -1 : 1));
            e.Handled = true;
        }
        else base.OnPreviewKeyDown(e);
    }

    private void MoveSelection(int target)
    {
        if (SelectedId is not { } id || target < 0 || target >= Items.Count || target == SelectedIndex) return;
        var focus = IsKeyboardFocusWithin;
        MoveRequested?.Invoke(id, target);
        if (focus)
        {
            UpdateLayout();
            (ItemContainerGenerator.ContainerFromIndex(SelectedIndex) as ListBoxItem)?.Focus();
        }
    }
}
