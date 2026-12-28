using System.Diagnostics;
using EndfieldLogs.Desktop.Overlays;

namespace EndfieldLogs.Desktop.Verification;

internal readonly record struct RenderCost(double LayoutMs, double DrawSubmitMs, double PresentMs, long AllocatedBytes);

internal static class RenderMeasurements
{
    internal static Action<OverlayWindow.RenderStage> Overlay(Action<RenderCost> record)
    {
        long start = 0, draw = 0, present = 0, bytes = 0;
        return stage =>
        {
            var now = Stopwatch.GetTimestamp();
            switch (stage)
            {
                case OverlayWindow.RenderStage.Layout:
                    start = now;
                    bytes = GC.GetAllocatedBytesForCurrentThread();
                    break;
                case OverlayWindow.RenderStage.Draw: draw = now; break;
                case OverlayWindow.RenderStage.Present: present = now; break;
                case OverlayWindow.RenderStage.Complete:
                    record(new(Stopwatch.GetElapsedTime(start, draw).TotalMilliseconds,
                        Stopwatch.GetElapsedTime(draw, present).TotalMilliseconds,
                        Stopwatch.GetElapsedTime(present, now).TotalMilliseconds,
                        GC.GetAllocatedBytesForCurrentThread() - bytes));
                    break;
            }
        };
    }

    internal static Action<bool> Timeline(Action<double, long> record)
    {
        long start = 0, bytes = 0;
        return rendering =>
        {
            if (rendering)
            {
                start = Stopwatch.GetTimestamp();
                bytes = GC.GetAllocatedBytesForCurrentThread();
            }
            else record(Stopwatch.GetElapsedTime(start).TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - bytes);
        };
    }
}
