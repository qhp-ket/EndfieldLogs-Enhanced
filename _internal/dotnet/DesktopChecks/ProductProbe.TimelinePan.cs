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
        scroll.BeginPan(new(300, 200));
        var initial = scroll.HorizontalOffset;
        scroll.AutoScroll(new(305, 202), .016); Show();
        check("middle_scroll_dead_zone", scroll.HorizontalOffset == initial && scroll.VerticalOffset == 0);
        scroll.AutoScroll(new(360, 204), .016); Show();
        var once = scroll.HorizontalOffset;
        scroll.AutoScroll(new(360, 204), .016); Show();
        check("middle_scroll_continues_without_drag", scroll.HorizontalOffset > once && once > initial && scroll.VerticalOffset == 0);
        var next = scroll.HorizontalOffset;
        scroll.AutoScroll(new(240, 204), .008);
        scroll.AutoScroll(new(240, 204), .024);
        Show();
        check("middle_scroll_independent_of_frame_rate", Math.Abs(scroll.HorizontalOffset - initial) < .01);
        scroll.AutoScroll(new(360, 204), .032);
        Show();
        scroll.AutoScroll(new(301, 260), .016); Show();
        check("middle_scroll_only_one_direction", Math.Abs(scroll.HorizontalOffset - next) < .01 && scroll.VerticalOffset > 0);
        scroll.EndPan();
        scroll.AutoScroll(new(480, 260), .02); Show();
        check("middle_scroll_stops_on_release", Math.Abs(scroll.HorizontalOffset - next) < .01);
        scroll.BeginPan(new(35, 125));
        scroll.PanTo(new(15, 125)); Show();
        check("timeline_pan_from_left_edge", Math.Abs(scroll.HorizontalOffset - next - 20) < .01);
        scroll.EndPan();
        next = scroll.HorizontalOffset;
        scroll.AnchorZoom(190);
        surface.Width = 3000; Show(); Show();
        check("timeline_zoom_keeps_left_time", Math.Abs(scroll.HorizontalOffset - next * 2) < 1);
        scroll.ScrollToRightEnd(); Show(); scroll.AnchorZoom(190);
        surface.Width = 2400; Show(); Show();
        check("timeline_zoom_pins_right_end", Math.Abs(scroll.HorizontalOffset - scroll.ScrollableWidth) < 1);
        surface.Height = 130;
        Show();
        var x = scroll.HorizontalOffset;
        scroll.ScrollHorizontally(120, false);
        Show();
        check("timeline_wheel_horizontal_only", scroll.HorizontalOffset < x && scroll.VerticalOffset == 0);
    }
}
