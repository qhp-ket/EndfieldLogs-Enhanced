using System.Diagnostics;
using System.Windows;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Vision;
using static EndfieldLogs.Desktop.Overlays.OverlayDrawing;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed class BuffDurationOverlay() : HudOverlay("buff_duration", HudStreams.Buffs)
{
    private BuffRow[]? visible;
    private sealed record Data(OverlayPalette Palette, BuffRow[] Rows, double Top, string Status);

    public override bool Animating
    {
        get
        {
            if (visible is null) return false;
            var now = Stopwatch.GetTimestamp();
            foreach (var row in visible)
                if (row.Slide.Offset(now) != 0) return true;
            return false;
        }
    }
    public override void ResetAnimation() => visible = null;

    private static string Seconds(double seconds) => seconds < 60 ? $"{seconds:0.0}s" :
        $"{(int)seconds / 60}:{(int)seconds % 60:00}";

    private string Scope => EvidenceView.Text(Settings.Get("scope"));
    public override OverlayLayout Measure(double dpi, double? width = null)
    {
        var palette = new OverlayPalette(Settings, Theme);
        var rows = Connected ? BuffRows.Select(Snapshot, Scope, (int)Parameter("max_rows", 5)) : [];
        if (Connected && Snapshot.Get("rows") is EvidenceArray)
        {
            if (visible is { } previous && SystemParameters.ClientAreaAnimation)
                BuffRow.Arrange(previous, rows, Stopwatch.GetTimestamp());
            visible = rows;
        }
        var top = HideTitleBar ? 0 : OverlayDrawing.Measure("效果倒计时", palette, dpi, 13, true).Height + 10;
        var line = OverlayDrawing.Measure("时间", palette, dpi, 14, true).Height + 14;
        var size = new Size(24 + 326 * palette.FontScale, top + line * Math.Max(rows.Length, 1) + 5);
        var hits = rows.Select((row, i) => new OverlayHit(new(12, top + line * i, size.Width - 24, line),
            $"{row.DisplayName} · {(row.LayerCount > 0 ? "最近施加 " : "")}{row.Source} → {row.Target}\n剩余约 {Seconds(row.Remaining)} / {Seconds(row.Duration)}\n{row.Code}")).ToArray();
        var status = !Connected ? "连接断开" : EvidenceView.Text(Snapshot.Get("status"), "等待抓包");
        if (Connected && rows.Length == 0 && Snapshot.Get("rows") is EvidenceArray &&
            status is "监控中" or "暂无计时效果")
            status = Scope switch
            {
                "active" => Snapshot.Get("controlled") is EvidenceText ? "主控暂无计时效果" : "等待主控观测",
                "team" => Number(Snapshot.Get("party_size")) >= 2 ? "暂无全队计时效果" : "等待队伍信息",
                _ => "暂无计时效果",
            };
        return new(size, hits, new Data(palette, rows, top, status));
    }

    public override void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double dpi, AvatarCache avatars, double pixelScale)
    {
        var data = (Data)layout.Data!; var palette = data.Palette; palette.PixelScale = pixelScale;
        Header(context, area, palette, dpi, data.Top, "BUFF 倒计时",
            Scope switch { "team" => "全队生效", "active" => "主控生效", _ => "即将结束优先" });
        if (data.Rows.Length == 0)
            Write(context, data.Status, new(12, data.Top, area.Width - 24, area.Height - data.Top), palette, dpi, 13, palette["muted"]);
        var track = palette.Mode == "transparent" ? Brush("#88526074") : Alpha(palette["muted"], .18);
        var now = Stopwatch.GetTimestamp();
        for (var index = 0; index < data.Rows.Length; index++)
        {
            var row = data.Rows[index]; var rect = layout.Hits[index].Area;
            var offset = visible == data.Rows ? row.Slide.Offset(now) : 0;
            if (offset != 0)
            {
                // Clip to the final hit area so neighbouring rows never paint over each other.
                context.PushClip(rect);
                rect.Offset(0, rect.Height * offset);
            }
            var dark = palette.Mode is "dark" or "transparent";
            var color = row.Remaining <= 3 ? Brush(dark ? "#ffab70" : "#b74d1c") : dark ? Brush("#67d4d9") : palette["accent"];
            var name = rect.Width * .57; var source = rect.Width * .23;
            var label = new Rect(rect.X, rect.Y, name - 4, rect.Height - 3);
            if (row.Suffix.Length > 0 && OverlayDrawing.Measure(row.DisplayName, palette, dpi, 13, true).Width > label.Width)
            {
                // Ellipsize only the effect name, never its expiry rank.
                var suffix = OverlayDrawing.Measure(row.Suffix, palette, dpi, 13, true).Width + 1;
                label.Width = Math.Max(0, label.Width - suffix);
                Write(context, row.Name, label, palette, dpi, 13, bold: true);
                Write(context, row.Suffix, new(label.Right, label.Y, suffix, label.Height), palette, dpi, 13, bold: true);
            }
            else Write(context, row.DisplayName, label, palette, dpi, 13, bold: true);
            Write(context, row.Source, new(rect.X + name, rect.Y, source, rect.Height - 3), palette, dpi, 12, palette["muted"]);
            Write(context, Seconds(row.Remaining), new(rect.X + name + source, rect.Y, rect.Width - name - source, rect.Height - 3),
                palette, dpi, 14, color, true, TextAlignment.Right);
            context.DrawRectangle(track, null, new(rect.Left, rect.Bottom - 4, rect.Width, 2.5));
            context.DrawRectangle(color, null, new(rect.Left, rect.Bottom - 4, rect.Width * Math.Min(1, row.Remaining / row.Duration), 2.5));
            if (offset != 0) context.Pop();
        }
    }
}
