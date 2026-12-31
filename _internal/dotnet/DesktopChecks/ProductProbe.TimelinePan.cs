using System.Windows;
using System.Windows.Controls;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    // Run scroll commands against a measured WPF viewport without moving or capturing the user's mouse.
    private static void CheckTimelinePan(Action<FrameworkElement, string, double, double, int> layout, Action<string, bool> check)
    {
        var surface = new Border { Width = 1600, Height = 1200 };
        var scroll = new TimelineScrollViewer
        {
            Content = surface,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        void Show() => layout(scroll, "dark", 640, 480, 100);
        Show();
        scroll.ScrollToHorizontalOffset(200);
        scroll.ScrollToVerticalOffset(150);
        Show();
        scroll.BeginPan(new(300, 200));
        scroll.PanTo(new(299, 201));
        Show();
        check("timeline_pan_ignores_jitter", scroll.HorizontalOffset == 200 && scroll.VerticalOffset == 150);
        scroll.PanTo(new(230, 190));
        Show();
        scroll.PanTo(new(250, 30));
        Show();
        check("timeline_pan_horizontal_lock", scroll.HorizontalOffset == 250 && scroll.VerticalOffset == 150);
        scroll.EndPan();
        scroll.PanTo(new(180, 30));
        Show();
        check("timeline_pan_release", scroll.Cursor == null && scroll.HorizontalOffset == 250 && scroll.VerticalOffset == 150);
        scroll.BeginPan(new(300, 200));
        scroll.PanTo(new(289, 265));
        Show();
        scroll.PanTo(new(20, 220));
        Show();
        check("timeline_pan_vertical_lock", scroll.HorizontalOffset == 250 && scroll.VerticalOffset == 130);
        scroll.PanTo(new(1000, 700));
        Show();
        check("timeline_pan_clamps_without_switching", scroll.HorizontalOffset == 250 && scroll.VerticalOffset == 0);
        scroll.EndPan();
        check("timeline_wheel_prefers_vertical", !scroll.ScrollHorizontally(-120, false));
        scroll.ScrollHorizontally(-120, true);
        Show();
        check("timeline_shift_wheel_horizontal", scroll.HorizontalOffset > 250 && scroll.VerticalOffset == 0);
        surface.Height = 130;
        Show();
        var x = scroll.HorizontalOffset;
        scroll.ScrollHorizontally(120, false);
        Show();
        check("timeline_wheel_horizontal_only", scroll.HorizontalOffset < x && scroll.VerticalOffset == 0);
    }
}
