using System.Windows;
using System.Windows.Media;
using static EndfieldLogs.Desktop.Overlays.OverlayDrawing;

namespace EndfieldLogs.Desktop.Overlays;

internal static class WolfBloodCard
{
    private static readonly SkewTransform Slant = CreateSlant();

    private static SkewTransform CreateSlant()
    {
        var transform = new SkewTransform(-12, 0);
        transform.Freeze();
        return transform;
    }

    internal static double Height(OverlayPalette palette, double dpi) =>
        Measure("16/16", palette, dpi, 16, true).Height + 25 * palette.FontScale;

    internal static void Draw(OverlayDrawContext context, Rect bounds, BuffRow row,
        OverlayPalette palette, double dpi, string value)
    {
        var s = palette.FontScale;
        var full = !row.Counting;
        var card = new Rect(bounds.Left, bounds.Top + 4 * s, bounds.Width, bounds.Height - 7 * s);
        var barHeight = 6 * s;
        var labelHeight = card.Height - barHeight - 5 * s;
        var tagWidth = Measure(row.DisplayName, palette, dpi, 14, true).Width + 20 * s;
        var white = Brush("#ffffff");
        var accent = Brush(full ? "#eb163f" : "#bf1438");
        context.DrawRectangle(Brush(full ? "#630c25" : "#251721"), null, card);

        // One transform for the angled label, edge and cells, with upright text above them.
        context.PushTranslation(card.Left, card.Top);
        context.PushTransform(Slant);
        var skew = -Slant.Value.M21;
        var cut = skew * labelHeight;
        context.DrawRectangle(accent, null, new(cut, 0, tagWidth, labelHeight));
        context.DrawRectangle(accent, null, new(card.Width - 4 * s, 0, 4 * s, labelHeight));
        context.DrawRectangle(accent, null, new(card.Width - 9 * s, 0, 2 * s, labelHeight));

        var barY = card.Height - barHeight - 4 * s;
        var left = 6 * s + skew * (barY + barHeight);
        var width = card.Width - 12 * s - skew * barHeight;
        if (full)
        {
            context.DrawRectangle(Brush("#953950"), null, new(left, barY, width, barHeight));
            context.DrawRectangle(row.Remaining <= 3 ? Brush("#ffcf83") : white, null,
                new(left, barY, width * row.Progress, barHeight));
        }
        else
        {
            var count = Math.Clamp(row.Capacity, 1, 64);
            var gap = 2 * s;
            var groupGap = 3 * s;
            var cell = (width - (count - 1) * gap - (count - 1) / 4 * groupGap) / count;
            var lit = Brush("#ff3858");
            var unlit = Brush("#59434f");
            for (var i = 0; i < count; i++)
            {
                var x = left + i * (cell + gap) + i / 4 * groupGap;
                context.DrawRectangle(i < row.Stacks ? lit : unlit, null, new(x, barY, cell, barHeight));
            }
        }
        context.Pop();
        context.Pop();

        Write(context, row.DisplayName, new(card.Left + cut / 2, card.Top, tagWidth, labelHeight),
            palette, dpi, 14, white, true, TextAlignment.Center);
        var source = card.Left + tagWidth + cut + 9 * s;
        var right = card.Right - 18 * s;
        var valueWidth = 69 * s;
        Write(context, row.Source, new(source, card.Top, right - source - valueWidth, labelHeight),
            palette, dpi, 13, Brush("#f4e6eb"));
        Write(context, value, new(right - valueWidth, card.Top, valueWidth, labelHeight),
            palette, dpi, 16, white, true, TextAlignment.Right);
    }
}
