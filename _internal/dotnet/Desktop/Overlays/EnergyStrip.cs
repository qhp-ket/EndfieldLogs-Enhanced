using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed record EnergyStrip(EnergyTotals Totals, string Label, string Tip)
{
    public static EnergyStrip? Create(EvidenceObject player, string metric)
    {
        if (EnergyTotals.Read(player) is not { } totals || totals is { Spent: 0, Recovered: 0, Refunded: 0 }) return null;
        var name = metric == "total_rd" ? "rDMG" : "DMG";
        var ratio = totals.Efficiency(OverlayDrawing.Number(player.Get(metric)));
        var value = ratio is { } n ? OverlayDrawing.Format(new EvidenceReal(n), compact: true) : "—";
        var label = $"净 {totals.Net:0.##} 格   {name}/格 {value}";
        var tip = $"{totals.Details}\n{name} / 净技力消耗  {ratio?.ToString("N2") ?? "—"}"
            + "\n黄色为净消耗，黄绿色为返还，绿色为恢复。"
            + (totals.Net < 0 ? "\n回能超过消耗，条内按回能比例显示。" : "");
        return new(totals, label, tip);
    }

    public void Draw(OverlayDrawContext context, Rect area, double maxSpent, double textWidth, OverlayPalette palette, double dpi)
    {
        OverlayDrawing.Write(context, Label, new(area.Right - textWidth, area.Top, textWidth, area.Height), palette, dpi,
            11, palette["muted"], align: TextAlignment.Right);
        if (maxSpent <= 0 || Totals.Spent <= 0) return;
        var width = Math.Max(0, area.Width - textWidth - 12) * Totals.Spent / maxSpent;
        var scale = width / Math.Max(Totals.Spent, Totals.Refunded + Totals.Recovered);
        var left = area.Left;
        void Segment(double amount, Brush color)
        {
            if (amount <= 0) return;
            var length = amount * scale;
            context.DrawRectangle(color, null, new(left, area.Top + (area.Height - 4) / 2, length, 4));
            left += length;
        }
        Segment(Totals.Net, EnergyDisplay.Spent);
        Segment(Totals.Refunded, EnergyDisplay.Refunded);
        Segment(Totals.Recovered, EnergyDisplay.Recovered);
    }
}
