using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Vision;
using static EndfieldLogs.Desktop.Overlays.OverlayDrawing;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed class ResourceOverlay() : HudOverlay("special_resource", HudStreams.Resources)
{
    private sealed record Item(string Key, string Operator, string Name, string Id, int Slot, double? Value,
        double? Max, string Quality, bool Timer)
    {
        public bool Full => !Timer && Quality == "observed" && Max > 0 && Max == Value;
        public string Label => Value is not double value ? "—" :
            Timer ? value <= 0 ? "未激活" : $"≈{value:0.0}s" : $"{value:0}" + (Max > 0 ? $"/{Max}" : "");
    }
    private sealed record Group(Rect Area, int First, int Count);
    private sealed record Data(OverlayPalette Palette, Item[] Items, List<Group> Groups, double Top,
        double Name, double Label, double Line, double Bar, string State);

    private IEnumerable<EvidenceObject> Rows => EvidenceView.Rows(Snapshot.Get("rows")).Take(12);
    protected override void Observe(long stamp)
    {
        var i = 0;
        foreach (var row in Rows)
        {
            var id = $"{Number(row.Get("slot"))}:{EvidenceView.Text(row.Get("character_key"))}:{EvidenceView.Text(row.Get("id"))}";
            var max = Number(row.Get("maximum"));
            var value = Number(row.Get("value"));
            bool? full = !Flag(row, "timer") && EvidenceView.Text(row.Get("quality")) == "observed" && max > 0 && value >= 0
                ? value == max : null;
            Pulses.Observe(i++, id, full, stamp);
        }
        for (; i < 12; i++) Pulses.Observe(i, "", null, stamp);
    }

    public override OverlayLayout Measure(double dpi, double? width = null)
    {
        var palette = new OverlayPalette(Settings, Theme);
        var items = Rows.Select(row => new Item(EvidenceView.Text(row.Get("character_key")),
            EvidenceView.Text(row.Get("display_name")), EvidenceView.Text(row.Get("name")), EvidenceView.Text(row.Get("id")),
            (int)Math.Clamp(Number(row.Get("slot")) ?? 0, 0, 3), Number(row.Get("value")), Number(row.Get("maximum")),
            Connected ? EvidenceView.Text(row.Get("quality")) : "held", Flag(row, "timer"))).ToArray();
        var name = OverlayDrawing.Measure("提弗洛斯", palette, dpi, 12, true).Width + 10;
        var label = OverlayDrawing.Measure("终结技持续", palette, dpi, 13).Width + 8;
        var number = OverlayDrawing.Measure("≈88.8s", palette, dpi, 16, true).Width + 4;
        var bar = Parameter("segment_width", 108);
        var line = Math.Max(24, OverlayDrawing.Measure("0", palette, dpi, 16, true).Height + 4);
        var top = HideTitleBar ? 0 : OverlayDrawing.Measure("特殊资源", palette, dpi, 13, true).Height + 10;
        var sizeX = 34 + name + label + bar + number;
        var y = top;
        List<OverlayHit> hits = []; List<Group> groups = [];
        for (var i = 0; i < items.Length;)
        {
            var first = i++;
            while (i < items.Length && items[i].Slot == items[first].Slot) i++;
            var count = i - first;
            var height = Math.Max(38 + line * .85, count * line + 8);
            groups.Add(new(new(12, y, sizeX - 24, height), first, count));
            for (var j = first; j < i; j++)
            {
                var item = items[j];
                var text = $"{item.Operator} · {item.Name} {item.Label}\n{Quality(item.Quality)}";
                if (item.Timer && item.Value > 0) text += "，按基础时长折算，延长效果可能影响秒数";
                hits.Add(new(new(12, y + height * (j - first) / count, sizeX - 24, height / count), text));
            }
            y += height;
        }
        var state = !Connected ? "连接断开" : items.Length == 0 ? "等待适用干员" :
            items.All(item => item.Value is null) ? "等待图像识别" : items.Any(item => item.Quality == "held") ? "· 沿用上次读数" : "";
        return new(new(sizeX, y + (items.Length == 0 ? line + 12 : 4)), hits,
            new Data(palette, items, groups, top, name, label, line, bar, state));
    }

    private static Brush Tint(string id, bool dark) => Brush(id switch
    {
        "flame" or "heat" => dark ? "#ff925c" : "#af4515",
        "arrow" or "sign" => dark ? "#baa3fa" : "#7853b3",
        "sword" => dark ? "#ffe251" : "#956804",
        "weapons" => dark ? "#ffbe73" : "#925410",
        _ => dark ? "#65d2df" : "#096f80",
    });

    public override void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double dpi, AvatarCache avatars, double pixelScale)
    {
        var d = (Data)layout.Data!; var palette = d.Palette; palette.PixelScale = pixelScale;
        Header(context, area, palette, dpi, d.Top, "特殊资源", d.State);
        if (d.Items.Length == 0)
            Write(context, "请在图像识别设置指定队伍，或启动抓包", new(12, d.Top, area.Width - 24, area.Height - d.Top), palette, dpi, 12, palette["muted"]);
        var empty = palette.Mode == "transparent" ? Brush("#88526074") : Alpha(palette["muted"], .22);
        foreach (var group in d.Groups)
        {
            var owner = d.Items[group.First];
            var rect = group.Area;
            if (group.First != 0)
                context.DrawLine(Pen(Alpha(palette["border"], .6), 1), rect.TopLeft, rect.TopRight);
            var icon = new Rect(rect.X + (d.Name - 29) / 2, rect.Y + (rect.Height - 29 - d.Line * .8) / 2, 29, 29);
            Portrait(context, avatars, owner.Key, icon, true, palette["muted"], (owner.Slot + 1).ToString(), palette, dpi);
            Write(context, owner.Operator, new(rect.X, icon.Bottom, d.Name, d.Line * .85), palette, dpi, 12,
                palette["foreground"], true, TextAlignment.Center);
            for (var index = group.First; index < group.First + group.Count; index++)
            {
                var item = d.Items[index];
                var line = layout.Hits[index].Area;
                var mid = line.Top + line.Height / 2;
                var muted = item.Quality is "held" or "unknown" || item.Value is null;
                var color = muted ? palette["muted"] : Tint(item.Id, palette.Mode is "dark" or "transparent");
                var ink = palette[muted ? "muted" : "foreground"];
                Write(context, item.Name, new(rect.X + d.Name + 6, line.Top, d.Label, line.Height), palette, dpi, 13, ink);
                var bar = new Rect(rect.X + d.Name + 6 + d.Label, mid - 4, d.Bar, 8);
                if (item.Max is > 0)
                {
                    var n = item.Timer ? 1 : (int)Math.Clamp(item.Max.Value, 1, 12);
                    var segment = (bar.Width - (n - 1) * 2) / n;
                    for (var i = 0; i < n; i++)
                    {
                        var track = new Rect(bar.X + (segment + 2) * i, bar.Y, segment, bar.Height);
                        context.DrawRoundedRectangle(empty, null, track, 1, 1);
                        var portion = Math.Clamp((item.Value ?? 0) / item.Max.Value * n - i, 0, 1);
                        if (portion > 0)
                            context.DrawRoundedRectangle(muted ? Alpha(color, .6) : color, null,
                                new(track.X, track.Y, segment * portion, track.Height), 1, 1);
                    }
                    if (item.Full) Sweep(context, index, bar);
                }
                var left = item.Max is > 0 ? bar.Right + 4 : bar.Left;
                Write(context, (item.Quality == "held" && item.Value.HasValue ? "·" : "") + item.Label,
                    new(left, line.Top, rect.Right - left, line.Height), palette, dpi, item.Timer ? 14 : 16,
                    item.Full ? color : ink, true, TextAlignment.Right);
            }
        }
    }
}
