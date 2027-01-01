using System.Diagnostics;
using System.Windows;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Vision;
using EndfieldLogs.Runtime.Overlays;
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
    private EnemyBuffFilter enemies = EnemyBuffFilter.All;

    public override void Configure(EvidenceObject settings, EvidenceObject theme)
    {
        base.Configure(settings, theme);
        enemies = EnemyBuffFilter.From(settings);
    }
    private static string Hint(BuffRow row)
    {
        var time = $"剩余约 {Seconds(row.Remaining)} / {Seconds(row.Duration)}";
        if (row.Capacity > 0)
            return $"{row.DisplayName} · {row.Source}\n" +
                (row.Counting ? $"当前 {row.Stacks} / {row.Capacity} 层" : time);
        return $"{row.DisplayName} · {(row.LayerCount > 0 ? "最近施加 " : "")}{row.Source} → {row.Target}\n{time}\n{row.Code}";
    }

    public override OverlayLayout Measure(double dpi, double? width = null)
    {
        var palette = new OverlayPalette(Settings, Theme);
        var rows = Connected ? BuffRows.Select(Snapshot, Scope, (int)Parameter("max_rows", 5),
            enemies, Settings.Get("slots") as EvidenceArray, Settings.Get("wolf_blood") is not EvidenceText { Value: "off" }) : [];
        if (Connected && Snapshot.Get("rows") is EvidenceArray)
        {
            if (visible is { } previous && SystemParameters.ClientAreaAnimation)
                BuffRow.Arrange(previous, rows, Stopwatch.GetTimestamp());
            visible = rows;
        }
        var top = HideTitleBar ? 0 : OverlayDrawing.Measure("BUFF 监控", palette, dpi, 13, true).Height + 10;
        var line = OverlayDrawing.Measure("时间", palette, dpi, 14, true).Height + 14;

        var status = !Connected ? "连接断开" : EvidenceView.Text(Snapshot.Get("status"), "等待抓包");
        if (Connected && rows.Length == 0 && Snapshot.Get("rows") is EvidenceArray &&
            status is "监控中" or "暂无计时效果")
            status = Scope switch
            {
                "active" => Snapshot.Get("controlled") is EvidenceText ? "主控暂无计时效果" : "等待主控观测",
                "team" => Number(Snapshot.Get("party_size")) >= 2 ? "暂无全队计时效果" : "等待队伍信息",
                "none" when !enemies.Any => "",
                _ => "暂无计时效果",
            };
        // Keep valid resize geometry even when a titleless, pinned-only surface is fully transparent.
        var empty = rows.Length == 0 && status.Length == 0;
        var contentWidth = 326 * palette.FontScale;
        var y = top;
        var hits = new OverlayHit[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            var height = rows[i].Capacity > 0 ? WolfBloodCard.Height(palette, dpi) : line;
            hits[i] = new(new(12, y, contentWidth, height), Hint(rows[i]));
            y += height;
        }
        if (rows.Length == 0 && !(empty && !HideTitleBar)) y += line;
        var size = new Size(24 + contentWidth, y + 5);
        return new(size, hits, new Data(palette, rows, top, status)) { SuppressSurface = empty && HideTitleBar };
    }

    public override void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double dpi, AvatarCache avatars, double pixelScale)
    {
        var data = (Data)layout.Data!; var palette = data.Palette; palette.PixelScale = pixelScale;
        Header(context, area, palette, dpi, data.Top, "BUFF 监控",
            Scope switch { "team" => "全队生效", "active" => "主控生效", "slot" => "选定位置",
                "none" => enemies.Any ? "敌方效果" : "特定监控", _ => "即将结束优先" });
        if (data.Rows.Length == 0 && data.Status.Length > 0)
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
            if (row.Capacity > 0)
            {
                WolfBloodCard.Draw(context, rect, row, palette, dpi, row.Counting ? $"{row.Stacks}/{row.Capacity}" : Seconds(row.Remaining));
                if (offset != 0) context.Pop();
                continue;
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
            context.DrawRectangle(color, null, new(rect.Left, rect.Bottom - 4, rect.Width * row.Progress, 2.5));
            if (offset != 0) context.Pop();
        }
    }
}
