using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EndfieldLogs.Desktop.Presentation;

// Keep item recycling enabled while scrolling the inner record list in DIPs.
// Only a wheel gesture owns the rendering callback. Dragging the thumb, navigating
// by keyboard, changing layouts and unloading the page all return control to WPF.
internal sealed class HistoryWheel
{
    private ScrollViewer? viewer;
    private double start, target;
    private long began;
    private long lastUpdate;
    private const double DurationMs = 130;

    internal static double Destination(double position, double previous, double limit, double step, int delta)
    {
        // Only accumulate forward motion. Reversing direction cancels the unfinished distance.
        var origin = Math.Sign(previous - position) == -Math.Sign(delta) ? previous : position;
        // Coalesced wheel messages can contain many detents. Never leave a long
        // tail of queued motion after the user stops or changes direction.
        var distance = origin - position - step * delta / Mouse.MouseWheelDeltaForOneLine;
        return Math.Clamp(position + Math.Clamp(distance, -2 * step, 2 * step), 0, limit);
    }

    internal static double Offset(double start, double end, double elapsedMs)
    {
        var t = Math.Clamp(elapsedMs / DurationMs, 0, 1);
        return start + (end - start) * (1 - (1 - t) * (1 - t) * (1 - t));
    }

    internal bool Scroll(ScrollViewer view, int delta, double step)
    {
        if (delta == 0 || view.ScrollableHeight <= 0 || SystemParameters.WheelScrollLines == 0)
        {
            Stop();
            return false;
        }
        start = view.VerticalOffset;
        target = Destination(start, viewer == view ? target : start, view.ScrollableHeight, step, delta);
        if (target == start || !SystemParameters.ClientAreaAnimation)
        {
            Stop();
            if (target != start) view.ScrollToVerticalOffset(target);
            return true;
        }
        began = Stopwatch.GetTimestamp();
        if (viewer != view)
        {
            Stop();
            viewer = view;
            CompositionTarget.Rendering += Render;
        }
        return true;
    }

    private void Render(object? sender, EventArgs args)
    {
        if (viewer is not { IsVisible: true } view) { Stop(); return; }
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(began, now).TotalMilliseconds;
        // WPF can re-enter Rendering after each layout invalidation. Coalesce those
        // sub-frame callbacks, including hosts where the composition clock changes.
        if (elapsed < DurationMs && Stopwatch.GetElapsedTime(lastUpdate, now).TotalMilliseconds < 5) return;
        lastUpdate = now;
        view.ScrollToVerticalOffset(Offset(start, target, elapsed));
        if (elapsed >= DurationMs) Stop();
    }

    internal void Stop()
    {
        if (viewer == null) return;
        CompositionTarget.Rendering -= Render;
        viewer = null;
        lastUpdate = 0;
    }
}
