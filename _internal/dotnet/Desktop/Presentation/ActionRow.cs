using System.Windows;
using System.Windows.Controls;

namespace EndfieldLogs.Desktop.Presentation;

// 两组操作优先靠两端排列。空间不足时整组换行，再允许组内按钮换行。
internal sealed class ActionRow : Panel
{
    private readonly UIElement left, right;
    private bool stacked;
    internal ActionRow(UIElement left, UIElement right)
    {
        this.left = left; this.right = right;
        Children.Add(left); Children.Add(right);
    }
    protected override Size MeasureOverride(Size available)
    {
        left.Measure(available);
        right.Measure(available);
        var a = left.DesiredSize; var b = right.DesiredSize;
        stacked = a.Width + b.Width + 8 > available.Width;
        return stacked ? new(Math.Max(a.Width, b.Width), a.Height + b.Height)
            : new(a.Width + b.Width + 8, Math.Max(a.Height, b.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var a = left.DesiredSize; var b = right.DesiredSize;
        left.Arrange(new Rect(0, 0, a.Width, stacked ? a.Height : size.Height));
        right.Arrange(new Rect(stacked ? 0 : size.Width - b.Width, stacked ? a.Height : 0,
            b.Width, stacked ? b.Height : size.Height));
        return size;
    }
}
