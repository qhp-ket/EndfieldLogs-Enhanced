using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class TimelineScrollViewer : ScrollViewer
{
    private Point? origin;
    private Point offset;
    private Orientation? direction;

    private TimeSpan? lastFrame;
    private bool moved;
    private Point pointer;
    private MouseButton? gesture;
    private int clicks;
    internal BattleTimeline? Timeline { get; set; }
    private (double Ratio, bool End, double Labels)? anchor;

    internal TimelineScrollViewer()
    {
        Unloaded += (_, _) => CancelGesture();
    }

    internal void AnchorZoom(double labels)
    {
        if (anchor != null || ViewportWidth <= 0) return;
        anchor = (HorizontalOffset / Math.Max(1, ExtentWidth - labels - 10),
            ScrollableWidth > 1 && ScrollableWidth - HorizontalOffset < 1, labels);
    }

    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        if (anchor is { } saved && e.ExtentWidthChange != 0)
        {
            anchor = null;
            ScrollToHorizontalOffset(saved.End ? ScrollableWidth :
                Math.Min(ScrollableWidth, saved.Ratio * Math.Max(1, ExtentWidth - saved.Labels - 10)));
        }
        base.OnScrollChanged(e);
    }

    private static bool IsDiagram(object source)
    {
        // The plot axis and reference line can be drawing visuals of their own.
        for (var node = source as Visual; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node is BattleTimeline or DamagePlot) return true;
            if (node is Control) return false;
        }
        return false;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (e.Handled || e.ChangedButton is not (MouseButton.Middle or MouseButton.Left) || Mouse.Captured != null ||
            (ScrollableWidth <= 0 && ScrollableHeight <= 0)) return;
        var point = e.GetPosition(this);
        if (!new Rect(0, 0, ViewportWidth, ViewportHeight).Contains(point)) return;
        // Keep native controls (curve selector, scrollbars) and column resizing
        // independent. Painted controls defer their clicks until button release.
        if (e.ChangedButton == MouseButton.Left && (Timeline == null ||
            !IsDiagram(e.OriginalSource) || Timeline.OnColumnDivider(e.GetPosition(Timeline)))) return;
        if (!CaptureMouse()) return;
        BeginPan(point);
        gesture = e.ChangedButton;
        clicks = e.ClickCount;
        pointer = point;
        Timeline?.DismissHover();
        if (gesture == MouseButton.Middle) CompositionTarget.Rendering += ScrollFrame;
        e.Handled = true;
    }

    private void ScrollFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (lastFrame is { } previous && now > previous)
            AutoScroll(pointer, (now - previous).TotalSeconds);
        lastFrame = now;
    }

    // Integrate velocity in logical pixels per second. Keep fractional movement
    // between frames and cap catch-up after the dispatcher has been blocked.
    internal void AutoScroll(Point point, double elapsedSeconds)
    {
        if (origin is not { } start || elapsedSeconds <= 0) return;
        var delta = point - start;
        var x = ScrollableWidth > 0 ? delta.X : 0;
        var y = ScrollableHeight > 0 ? delta.Y : 0;
        var horizontal = Math.Abs(x) >= Math.Abs(y);
        var distance = horizontal ? x : y;
        if (Math.Abs(distance) <= 8) { Cursor = Cursors.ScrollAll; return; }
        Cursor = horizontal ? Cursors.ScrollWE : Cursors.ScrollNS;
        var speed = Math.CopySign(Math.Min(2400, (Math.Abs(distance) - 8) * 9), distance);
        var step = speed * Math.Min(elapsedSeconds, .05);
        if (horizontal)
        {
            offset.X = Math.Clamp(offset.X + step, 0, ScrollableWidth);
            ScrollInfo?.SetHorizontalOffset(offset.X);
        }
        else
        {
            offset.Y = Math.Clamp(offset.Y + step, 0, ScrollableHeight);
            ScrollInfo?.SetVerticalOffset(offset.Y);
        }
    }

    internal void BeginPan(Point point)
    {
        origin = point;
        moved = false;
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
            moved |= Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                     Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance;
            var horizontal = ScrollableWidth > 0 && (ScrollableHeight <= 0 || Math.Abs(delta.X) >= Math.Abs(delta.Y));
            if (horizontal && (ScrollableWidth <= 0 || Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance)) return;
            if (!horizontal && (ScrollableHeight <= 0 || Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)) return;
            direction = horizontal ? Orientation.Horizontal : Orientation.Vertical;
            Cursor = horizontal ? Cursors.ScrollWE : Cursors.ScrollNS;
        }
        if (direction == Orientation.Horizontal) ScrollInfo?.SetHorizontalOffset(Math.Clamp(offset.X - delta.X, 0, ScrollableWidth));
        else ScrollInfo?.SetVerticalOffset(Math.Clamp(offset.Y - delta.Y, 0, ScrollableHeight));
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (origin == null || !IsMouseCaptured) return;
        pointer = e.GetPosition(this);
        if (gesture == MouseButton.Left) PanTo(pointer);
        e.Handled = true;
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);
        if (origin == null || e.ChangedButton != gesture || !IsMouseCaptured) return;
        var click = gesture == MouseButton.Left && !moved;
        var at = Timeline == null ? default : TranslatePoint(origin.Value, Timeline);
        ReleaseMouseCapture();
        if (click) Timeline?.ClickAt(at, clicks);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (ReferenceEquals(e.OriginalSource, this)) EndPan();
    }

    private void CancelGesture()
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
        EndPan();
    }

    internal void EndPan()
    {
        if (origin == null) return;
        if (gesture == MouseButton.Middle) CompositionTarget.Rendering -= ScrollFrame;
        lastFrame = null;
        gesture = null;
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
