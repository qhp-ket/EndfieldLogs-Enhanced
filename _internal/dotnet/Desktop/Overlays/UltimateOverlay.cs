using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Vision;
using static EndfieldLogs.Desktop.Overlays.OverlayDrawing;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed class UltimateOverlay() : HudOverlay("ultimate", HudStreams.Ultimate)
{
    private sealed record Gauge(string Key, string Label, string Denominator, double Progress, string Element,
        bool Ready, bool Muted, string Efficiency, string Tip);
    private sealed record Data(OverlayPalette Palette, Gauge[] Gauges, double Header, double Bar, double Height,
        double Portrait, double Font, double Line, string Status);

    protected override void Observe(long stamp)
    {
        var slots = Slots();
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (Flag(slot, "confirming")) continue;
            bool? full = Flag(slot, "ready") ? true :
                EvidenceView.Text(slot.Get("quality")) is "observed" or "estimated" ? false : null;
            Pulses.Observe(i, EvidenceView.Text(slot.Get("character_key")), full, stamp,
                canRearm: Number(slot.Get("progress")) is < .8);
        }
    }

    private Gauge Read(EvidenceObject row, int index)
    {
        var key = EvidenceView.Text(row.Get("character_key"));
        var quality = EvidenceView.Text(row.Get("quality"));
        var ready = Connected && Flag(row, "ready");
        var muted = !Connected || !ready && quality is "held" or "unknown" or "";
        var maximum = Number(row.Get("maximum"));
        var fraction = Math.Clamp(Number(row.Get("progress")) ?? 0, 0, 1);
        var denominator = maximum is > 0 ? "/" + maximum.Value.ToString("0.#") : "";
        var label = "—";
        if (quality is "estimated" or "observed" or "held" && Number(row.Get("progress")) is not null)
        {
            var actual = Number(row.Get("observed"));
            var prefix = ready ? "" : quality == "held" ? "·" : actual.HasValue ? "" : "≈";
            var full = ready || quality == "held" && fraction == 1;
            if (maximum is > 0)
            {
                var current = actual ?? (full ? maximum.Value : Math.Min(Math.Ceiling(maximum.Value) - 1, Math.Round(fraction * maximum.Value)));
                label = prefix + current.ToString("0.#");
            }
            else label = prefix + (full ? 100 : Math.Min(99, Math.Round(fraction * 100))) + "%";
        }
        var name = EvidenceView.Text(row.Get("display_name"), $"位置 {index + 1}");
        var tip = $"{name} · 终结技 {label}{denominator}\n{(Connected ? Quality(quality) : "连接断开")}";
        var efficiency = Connected && Number(row.Get("charge_efficiency")) is double gain && double.IsFinite(gain) && gain >= 0
            ? gain.ToString("0.#%") : "—";
        tip += "\n充能效率 " + (efficiency == "—" ? "未知（等待队伍属性）" : efficiency);
        if (ready) tip += "\n已确认就绪";
        if (maximum is not > 0) tip += "\n未确认充能上限，按比例显示";
        return new(key, label, denominator, fraction, EvidenceView.Text(row.Get("element")), ready, muted, efficiency, tip);
    }

    public override OverlayLayout Measure(double dpi, double? width = null)
    {
        var palette = new OverlayPalette(Settings, Theme);
        var slots = Slots().Select(Read).ToArray();
        var gap = Parameter("slot_gap", 12); var bar = Parameter("bar_width", 24); var height = Parameter("bar_height", 112);
        var portrait = Parameter("portrait_size", 44); var font = Parameter("number_size", 18);
        var header = HideTitleBar ? 0 : OverlayDrawing.Measure("终结技", palette, dpi, 13, true).Height + 10;
        var line = OverlayDrawing.Measure("≈100", palette, dpi, font, true).Height + 7;
        // Reserve the widest expected label so charging and discharging cannot move the window.
        var textWidth = OverlayDrawing.Measure("888.8", palette, dpi, font, true).Width +
            OverlayDrawing.Measure("/888", palette, dpi, font * .66).Width + 5;
        var efficiency = OverlayDrawing.Measure("888.8%", palette, dpi, 12, true);
        var cell = Math.Max(Math.Max(bar, portrait) + 5, Math.Max(textWidth, efficiency.Width + 6));
        var size = new Size(24 + cell * 4 + gap * 3, header + line + height + portrait + 24 + efficiency.Height);
        var status = !Connected ? "连接断开" : slots.All(g => g.Label == "—") ? "等待图像识别" :
            slots.Any(g => g.Muted && g.Label != "—") ? "· 沿用上次读数" : slots.Any(g => g.Label.Contains('≈')) ? "≈ 画面估算" : "";
        var hits = slots.Select((gauge, index) => new OverlayHit(
            new(12 + index * (cell + gap), header, cell, size.Height - header), gauge.Tip)).ToArray();
        return new(size, hits, new Data(palette, slots, header, bar, height, portrait, font, line, status));
    }

    private static Brush Element(string element) => Brush(element switch
    {
        "Pulse" => "#ffd947", "Fire" => "#ff7751", "Cryst" => "#57dafa", "Natural" => "#9ce76c",
        "Physical" => "#fff0ca", _ => "#b6c6d7",
    });

    public override void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double dpi, AvatarCache avatars, double pixelScale)
    {
        var data = (Data)layout.Data!; var palette = data.Palette; palette.PixelScale = pixelScale;
        Header(context, area, palette, dpi, data.Header, "终结技", data.Status);
        var dark = palette.Mode is "dark" or "transparent";
        for (var i = 0; i < 4; i++)
        {
            var cell = layout.Hits[i].Area;
            var gauge = data.Gauges[i];
            var color = gauge.Muted ? Brush("#8795a4") : Element(gauge.Element);
            var edge = gauge.Ready ? dark ? color : palette["ready"] : palette["border"];
            var center = cell.X + cell.Width / 2;
            var labelWidth = OverlayDrawing.Measure(gauge.Label, palette, dpi, data.Font, true).Width + 2;
            var denominatorWidth = OverlayDrawing.Measure(gauge.Denominator, palette, dpi, data.Font * .66).Width + 2;
            var start = center - (labelWidth + denominatorWidth) / 2;
            var ink = gauge.Muted ? palette["muted"] : gauge.Ready && dark ? color : palette["foreground"];
            Write(context, gauge.Label, new(start, cell.Y, labelWidth, data.Line), palette, dpi, data.Font, ink, true);
            Write(context, gauge.Denominator, new(start + labelWidth, cell.Y + data.Font * .12, denominatorWidth, data.Line),
                palette, dpi, data.Font * .66, palette["muted"]);

            var bar = new Rect(center - data.Bar / 2, cell.Y + data.Line, data.Bar, data.Height);
            context.DrawRoundedRectangle(Brush("#e2151922"), Pen(edge, gauge.Ready ? 2.5 : 1), bar, 3, 3);
            var fill = (bar.Height - 5) * gauge.Progress;
            if (fill > 0)
            {
                var progress = new Rect(bar.X + 2.5, bar.Bottom - 2.5 - fill, bar.Width - 5, fill);
                context.DrawRectangle(color, null, progress);
                context.DrawRectangle(Brush("#aaffffff"), null, new(progress.X, progress.Y, progress.Width, Math.Min(2, fill)));
            }
            for (var tick = 1; tick <= 3; tick++)
                context.DrawRectangle(Brush("#700d141d"), null, new(bar.X + 2, bar.Y + data.Height * tick / 4, bar.Width - 4, 1.5));

            var icon = new Rect(center - data.Portrait / 2, bar.Bottom + 9, data.Portrait, data.Portrait);
            var mid = new Point(center, icon.Y + icon.Height / 2);
            context.DrawEllipse(Brush("#c52e3643"), Pen(edge, gauge.Ready ? 3 : 1), mid, icon.Width / 2 + 1, icon.Width / 2 + 1);
            Portrait(context, avatars, gauge.Key, icon, true, Brush("#ffffff"), (i + 1).ToString(), palette, dpi);
            if (gauge.Muted) context.DrawEllipse(Brush("#87091019"), null, mid, icon.Width / 2, icon.Width / 2);
            if (gauge.Ready) Ring(context, i, icon, edge);
            Write(context, gauge.Efficiency, new(cell.X, icon.Bottom + 6, cell.Width, cell.Bottom - icon.Bottom - 10),
                palette, dpi, 12, palette[gauge.Efficiency == "—" ? "muted" : "foreground"], true, TextAlignment.Center);
        }
    }
}
