using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class TimelineScrollViewer : ScrollViewer
{
    private Point? origin;
    private Point offset;
    private Orientation? direction;

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (e.Handled || e.ChangedButton != MouseButton.Middle || Mouse.Captured != null ||
            (ScrollableWidth <= 0 && ScrollableHeight <= 0)) return;
        var point = e.GetPosition(this);
        if (!new Rect(0, 0, ViewportWidth, ViewportHeight).Contains(point) || !CaptureMouse()) return;
        BeginPan(point);
        e.Handled = true;
    }

    internal void BeginPan(Point point)
    {
        origin = point;
        offset = new(HorizontalOffset, VerticalOffset);
        direction = null;
        Cursor = Cursors.ScrollAll;
    }

    internal void PanTo(Point point)
    {
        // Coordinates stay relative to the viewport as the diagram moves below the pointer.
        if (origin is not { } start) return;
        var delta = point - start;
        if (direction == null)
        {
            var horizontal = Math.Abs(delta.X) >= Math.Abs(delta.Y);
            if (horizontal && (ScrollableWidth <= 0 || Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance)) return;
            if (!horizontal && (ScrollableHeight <= 0 || Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)) return;
            direction = horizontal ? Orientation.Horizontal : Orientation.Vertical;
            Cursor = horizontal ? Cursors.ScrollWE : Cursors.ScrollNS;
        }
        if (direction == Orientation.Horizontal) ScrollToHorizontalOffset(offset.X - delta.X);
        else ScrollToVerticalOffset(offset.Y - delta.Y);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (origin == null || !IsMouseCaptured) return;
        if (e.MiddleButton == MouseButtonState.Released) ReleaseMouseCapture();
        else PanTo(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);
        if (origin == null || e.ChangedButton != MouseButton.Middle || !IsMouseCaptured) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (ReferenceEquals(e.OriginalSource, this)) EndPan();
    }

    internal void EndPan()
    {
        if (origin == null) return;
        origin = null;
        direction = null;
        ClearValue(CursorProperty);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (origin != null || ScrollHorizontally(e.Delta, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)))
            e.Handled = true;
        else base.OnMouseWheel(e);
    }

    internal bool ScrollHorizontally(int delta, bool shift)
    {
        if (ScrollableWidth <= 0 || (!shift && ScrollableHeight > 0) || delta == 0 || ScrollInfo == null) return false;
        if (delta > 0) ScrollInfo.MouseWheelLeft();
        else ScrollInfo.MouseWheelRight();
        return true;
    }
}
