using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EndfieldLogs.Desktop.Presentation;

/// <summary>Shared page sections; typography and colors follow the owning window.</summary>
internal sealed class PageCard : Border
{
    private PageCard()
    {
        CornerRadius = new(6); BorderThickness = new(1);
        SetResourceReference(BorderBrushProperty, "PageCardBorder"); SetResourceReference(BackgroundProperty, "PageCardBackground");
    }

    internal PageCard(UIElement content, Thickness padding) : this()
    {
        Padding = padding;
        Child = content;
    }

    internal PageCard(string title, UIElement content, bool compact = false) : this()
    {
        DockPanel body = new();
        var heading = Ui.Text(title, compact ? 15 : null);
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = compact ? new(16, 9, 16, 9) : new(20, 12, 20, 12);
        Border header = new() { Child = heading, BorderThickness = new(0, 0, 0, 1) }; header.SetResourceReference(BorderBrushProperty, "PageCardBorder");
        DockPanel.SetDock(header, Dock.Top); body.Children.Add(header);
        Border padded = new() { Padding = compact ? new(10, 6, 10, 6) : new(20, 18, 20, 18), Child = content }; body.Children.Add(padded); Child = body;
    }
}
