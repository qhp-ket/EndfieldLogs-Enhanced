using System.Windows;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed record EnergyStrip(EnergyTotals Totals, string Label, string Tip)
{
    public double Extent => Math.Max(Totals.Spent, Totals.Refunded + Totals.Recovered);

    public static EnergyStrip? Create(EvidenceObject player, string metric)
    {
        if (EnergyTotals.Read(player) is not { } totals || totals is { Spent: 0, Recovered: 0, Refunded: 0 }) return null;
        var name = metric == "total_rd" ? "rDMG" : "DMG";
        var ratio = totals.Efficiency(OverlayDrawing.Number(player.Get(metric)));
        var value = ratio is { } n ? OverlayDrawing.Format(new EvidenceReal(n), compact: true) : "—";
        var label = $"净 {totals.Net:0.##} 格   {name}/格 {value}";
        var tip = $"{totals.Details}\n{name} / 净技力消耗  {ratio?.ToString("N2") ?? "—"}"
            + "\n上条黄色为消耗，下条黄绿色为返还、绿色为恢复。最长一段的长刻度为一格，短刻度为半格。";
        return new(totals, label, tip);
    }

    public void Draw(OverlayDrawContext context, Rect area, double maxEnergy, double textWidth, OverlayPalette palette, double dpi)
    {
        OverlayDrawing.Write(context, Label, new(area.Right - textWidth, area.Top, textWidth, area.Height), palette, dpi,
            11, palette["muted"], align: TextAlignment.Right);
        var available = area.Width - textWidth - 12;
        if (maxEnergy <= 0 || available <= 0) return;
        var scale = available / maxEnergy;
        var light = palette.Mode == "light" || palette.Industrial;
        var stroke = Math.Clamp(1 / Math.Max(.5, palette.PixelScale), .7, 1.25);
        var edge = OverlayDrawing.Brush(light ? "#ac414332" : "#c7131b25");
        var middle = area.Top + area.Height / 2;
        const double height = 4;

        void Outline(Rect band)
        {
            band.Inflate(stroke, stroke);
            context.DrawRectangle(edge, null, band);
        }

        var cost = new Rect(area.Left, middle - 1 - height, Totals.Spent * scale, height);
        if (cost.Width > 0)
        {
            Outline(cost);
            context.DrawRectangle(light ? OverlayDrawing.Brush("#efb41e") : EnergyDisplay.Spent, null, cost);
        }

        // End at the cost bar's right edge unless gains exceed cost. Never extend left of the row.
        var gains = Totals.Refunded + Totals.Recovered;
        var left = area.Left + Math.Max(0, Totals.Spent - gains) * scale;
        var refund = new Rect(left, middle + 1, Totals.Refunded * scale, height);
        var recovery = new Rect(refund.Right, refund.Top, Totals.Recovered * scale, height);
        if (gains > 0)
        {
            Outline(new(left, refund.Top, gains * scale, height));
            if (refund.Width > 0)
                context.DrawRectangle(light ? OverlayDrawing.Brush("#99c235") : EnergyDisplay.Refunded, null, refund);
            if (recovery.Width > 0)
                context.DrawRectangle(light ? OverlayDrawing.Brush("#149764") : EnergyDisplay.Recovered, null, recovery);
            if (Math.Min(refund.Width, recovery.Width) >= stroke)
                context.DrawRectangle(edge, null, new(recovery.Left - stroke / 2, recovery.Top, stroke, height));
        }

        // Only one segment carries ticks. Ties prefer cost, then recovery.
        var longest = recovery.Width >= refund.Width ? recovery : refund;
        if (cost.Width >= longest.Width) longest = cost;
        DrawTicks(context, longest, scale, stroke);
    }

    private static void DrawTicks(OverlayDrawContext context, Rect segment, double pixelsPerBar, double stroke)
    {
        // One bar is 100 ATB. Keep ticks on the true grid when the display is too dense for half-bars.
        if (pixelsPerBar < 2 * stroke) return;
        int step = pixelsPerBar < 4 * stroke ? 2 : 1;
        var ink = OverlayDrawing.Brush("#b516242c");
        for (int half = step; half * .5 * pixelsPerBar <= segment.Width; half += step)
        {
            var height = half % 2 == 0 ? segment.Height : segment.Height / 2;
            var x = Math.Min(segment.Left + half * .5 * pixelsPerBar - stroke / 2, segment.Right - stroke);
            context.DrawRectangle(ink, null, new(x, segment.Bottom - height, stroke, height));
        }
    }
}
