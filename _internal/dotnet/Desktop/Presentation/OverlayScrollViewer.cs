using System.Windows.Controls;
using System.Windows.Input;

namespace EndfieldLogs.Desktop.Presentation;

// In stacked layouts the outer page must still scroll when a nested pane cannot.
internal sealed class OverlayScrollViewer : ScrollViewer
{
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (VerticalScrollBarVisibility == ScrollBarVisibility.Disabled) return;
        if (e.Delta < 0 ? VerticalOffset >= ScrollableHeight : VerticalOffset <= 0) return;
        base.OnMouseWheel(e);
    }
}
