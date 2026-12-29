using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed partial class DamageOverlay
{
    private sealed record DamageGrid(double Dpi, OverlayPalette Palette, string Metric, Column[] Columns,
        HeaderCell[] HeaderCells, double Width, double[] Widths, double NameWidth, double Avatar,
        double Header, double Heading, double RowHeight, double Footer, double ActionWidth, double EnergyHeight, double EnergyWidth);

    // Dimensions depend on the skin, settings and DPI. Only the row count affects the size of a live frame.
    private DamageGrid? grid;
    private DamageGrid MeasureGrid(double dpi)
    {
        if (grid is not null && grid.Dpi == dpi) return grid;
        var palette = new OverlayPalette(settings, theme); var industrial = palette.Industrial;
        var metric = EvidenceView.Text(settings.Get("bar_mode")) == "dps" ? "total_damage" : "total_rd";
        var shown = settings.Get("columns") is EvidenceArray items
            ? columns.Where(column => items.Items.Any(value => value is EvidenceText key && key.Value == column.Key)).ToArray()
            : columns;
        var normal = OverlayDrawing.Measure("角色", palette, dpi, industrial ? 15 : 13, industrial);
        var secondary = OverlayDrawing.Measure("CRIT", palette, dpi, industrial ? 10 : 13);
        var avatar = EvidenceView.Text(settings.Get("show_character_avatars")) == "off" ? 0 : 40 * Math.Clamp(OverlayDrawing.Parameter(settings, "avatar_size_percent", 100) / 100, .5, 3);
        var rowHeight = Math.Max(avatar + (industrial ? 12.5 : 10), normal.Height + secondary.Height + 10);
        var energyHeight = Math.Max(14, OverlayDrawing.Measure("净技力", palette, dpi, 11).Height + 3);
        rowHeight += energyHeight;
        var energyWidth = OverlayDrawing.Measure("净 -888.88 格   rDMG/格 8,888,888", palette, dpi, 11).Width + 4;
        var nameWidth = MeasureNames(palette, dpi, metric, avatar);
        var widths = MeasureColumns(palette, dpi, shown);
        var hideTitle = settings.Get("_hide_title_bar") is EvidenceBoolean { Value: true };
        var headerCells = hideTitle ? [] : MeasureHeader(palette, dpi);
        var footerFont = industrial ? 10 : 13;
        var actionWidth = OverlayDrawing.Measure("返回实时", palette, dpi, footerFont, true).Width + 16;
        var footerWidth = 48 + actionWidth + OverlayDrawing.Measure(
            "未记录 · 历史记录 · 附着贡献", palette, dpi, footerFont).Width;
        var naturalWidth = FitColumns(headerCells, nameWidth, widths, Math.Max(energyWidth + 150, footerWidth));
        var header = hideTitle ? 0 : Math.Max(industrial ? 60 : 68, headerCells.Max(cell => cell.Height));
        var heading = normal.Height + 12; var footer = secondary.Height + (industrial ? 10 : 18);
        return grid = new(dpi, palette, metric, shown, headerCells, naturalWidth, widths, nameWidth, avatar,
            header, heading, rowHeight, footer, actionWidth, energyHeight, energyWidth);
    }

    private readonly record struct HeaderCell(string Label, double FontSize, double Width,
        double LabelHeight, double Height);

    private static HeaderCell[] MeasureHeader(OverlayPalette palette, double dpi)
    {
        var industrial = palette.Industrial;
        var labels = industrial ? industrialHeaderLabels : headerLabels;
        var size = industrial ? 30 : 20;
        return [
            Cell(labels[0], DamageNumbers.AmountSample, size),
            Cell(labels[1], "888,888.8", size),
            Cell(labels[2], "888:88:88", industrial ? 17 : 20)
        ];

        HeaderCell Cell(string label, string reserve, double font)
        {
            var title = OverlayDrawing.Measure(label, palette, dpi);
            var sample = OverlayDrawing.Measure(reserve, palette, dpi, font, true, mono: industrial);
            return new(label, font, Math.Max(title.Width, sample.Width) + 16,
                title.Height + 8, title.Height + sample.Height + (industrial ? 28 : 20));
        }
    }

    private static double MeasureNames(OverlayPalette palette, double dpi, string metric, double avatar)
    {
        var industrial = palette.Industrial;
        double Name(string value) => OverlayDrawing.Measure(value, palette, dpi, industrial ? 15 : 13, industrial).Width;
        var label = Math.Max(Name("五字干员名"), OverlayDrawing.Measure("CRIT 100.0%", palette, dpi, industrial ? 10 : 13).Width);
        var heading = OverlayDrawing.Measure(MetricHeading(metric), palette, dpi).Width + 8;
        return Math.Clamp(Math.Max(heading, label + avatar + 22), 130, 420);
    }

    private static double[] MeasureColumns(OverlayPalette palette, double dpi, Column[] columns)
    {
        var industrial = palette.Industrial;
        double Number(string text) => OverlayDrawing.Measure(text, palette, dpi, industrial ? 19 : 13,
            bold: industrial, mono: industrial).Width;
        var amount = Math.Max(Number(DamageNumbers.AmountSample), Number("8,888.88M"));
        var rate = Number(DamageNumbers.RateSample);
        var widths = new double[columns.Length];
        for (var i = 0; i < columns.Length; i++)
        {
            var reserve = columns[i].Key.EndsWith("_rate", StringComparison.Ordinal) ? rate : amount;
            var widest = Math.Max(reserve, OverlayDrawing.Measure(columns[i].Label, palette, dpi).Width);
            widths[i] = Math.Max(80, widest + 20);
        }
        return widths;
    }

    private static double FitColumns(HeaderCell[] header, double names, double[] columns, double minimum)
    {
        // Leave the close button its own space. A short clock need not take up as much room as team damage.
        var titleWidth = header.Sum(cell => cell.Width) + 48;
        var tableWidth = names + columns.Sum() + 24;
        var baseline = columns.Length == 4 ? 576 : 320;
        var width = Math.Ceiling(Math.Max(Math.Max(baseline, minimum), Math.Max(titleWidth, tableWidth)));
        for (var i = 0; i < header.Length; i++)
            header[i] = header[i] with { Width = header[i].Width + (width - titleWidth) / header.Length };
        for (var i = 0; i < columns.Length; i++)
            columns[i] += (width - tableWidth) / columns.Length;
        return width;
    }
}
