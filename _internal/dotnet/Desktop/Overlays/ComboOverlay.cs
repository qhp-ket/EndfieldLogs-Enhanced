using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Vision;
using static EndfieldLogs.Desktop.Overlays.OverlayDrawing;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed class ComboOverlay() : HudOverlay("combo_skill", HudStreams.Combo)
{
    private sealed record Slot(string Key, string Name, string Status, bool Held, double? Progress, double? Seconds,
        string Label, string Tip)
    {
        public bool Ready => Status == "ready" && !Held;
        public bool Inactive => Held || Status is "unknown" or "dead" or "empty";
    }
    private sealed record Data(OverlayPalette Palette, Slot[] Slots, bool Bars, double Avatar, double Top,
        double Row, double LabelHeight, string Status, string Art);

    private bool Uncertain(EvidenceObject row) => !Connected || Flag(row, "held") || Flag(row, "stale") ||
        Snapshot.Get("frame_valid") is EvidenceBoolean { Value: false };

    protected override void Observe(long stamp)
    {
        var slots = Slots();
        for (var i = 0; i < slots.Length; i++)
        {
            var row = slots[i];
            var key = EvidenceView.Text(row.Get("character_key"));
            var status = EvidenceView.Text(row.Get("status"));
            if (status == "ready" && Uncertain(row) && Pulses.Confirmed(i, key)) continue;
            bool? ready = Uncertain(row) ? null : status switch
            {
                "ready" => true, "cooldown" => false, _ => null,
            };
            var amount = Number(row.Get("progress"));
            // An empty rail can precede the first paint of a newly opened HUD.
            if (ready == false && amount is <= .02 && !Pulses.Confirmed(i, key)) continue;
            Pulses.Observe(i, key, ready, stamp, canRearm: amount is < .8);
        }
    }

    private Slot Read(EvidenceObject item, int index)
    {
        var status = EvidenceView.Text(item.Get("status"), "unknown");
        var held = Uncertain(item);
        var progress = Number(item.Get("progress")) is { } p ? Math.Clamp(p, 0, 1) : (double?)null;
        var remaining = Number(item.Get("estimated_remaining_ms")) / 1000;
        var actor = EvidenceView.Text(item.Get("character_key"));
        var keepReady = Connected && Pulses.Confirmed(index, actor) &&
            (status == "ready" || status == "cooldown" && progress >= .8);
        // Preserve the confirmed card through temporary dimming. An extrapolated ready
        // slot remains visibly approximate until an actual full bar has been seen.
        if (keepReady) { status = "ready"; progress = 1; remaining = 0; }
        var label = status switch
        {
            "ready" => held && !keepReady ? "≈就绪" : "CD 就绪", "unknown" => "—", "dead" => "阵亡", "empty" => "空位",
            _ => (progress is { } value ? (value * 100).ToString("N0") + "%" : "—") + " · " +
                (remaining is { } seconds ? "≈" + seconds.ToString("N1") + "s" : "—"),
        };
        var name = EvidenceView.Text(item.Get("display_name"), "位置 " + (index + 1));
        var tip = name + "\n" + label + "\n" + (held ? "沿用上次识别，秒数按已有速度估算" :
            status == "unknown" ? "暂时无法识别" : "图像观测") + "，CD 就绪不等于满足连携触发条件";
        var key = Settings.Get("show_character_avatars") is EvidenceText { Value: "off" } ? "" : actor;
        return new(key, name, status, held && !keepReady, progress, remaining, label, tip);
    }

    public override OverlayLayout Measure(double dpi, double? width = null)
    {
        var palette = new OverlayPalette(Settings, Theme);
        var bars = Settings.Get("display_style") is EvidenceText { Value: "bars" };
        var art = EvidenceView.Text(Settings.Get("art_style"), "classic");
        var font = OverlayDrawing.Measure("角色", palette, dpi);
        var avatar = (bars ? 32 : 60) * Math.Clamp(Parameter("avatar_size_percent", 100) / 100, .5, 3);
        var slots = Slots().Select(Read).ToArray();
        var held = slots.Any(s => s.Held && s.Status != "unknown");
        var state = held ? "沿用上次状态" : EvidenceView.Text(Snapshot.Get("status"), "等待图像识别");
        if (!Connected) state = "连接断开";
        var top = HideTitleBar ? 0 : font.Height + 18; double row; Size size;
        if (bars)
        {
            row = Math.Max(avatar + 10, font.Height * 2 + 12);
            var natural = Math.Max(420, avatar + slots.Max(s => OverlayDrawing.Measure(s.Name, palette, dpi).Width) + 200 * palette.FontScale);
            size = new(natural, top + row * 4 + 8);
        }
        else
        {
            var cell = Math.Max(Math.Max(90, OverlayDrawing.Measure("99% · ≈12.5s", palette, dpi).Width + 10), Math.Max(avatar + 20, Math.Min(180, slots.Max(s => OverlayDrawing.Measure(s.Name, palette, dpi).Width + 12))));
            row = avatar + font.Height * 2 + 24; size = new(cell * 4 + 24, top + row + 8);
        }
        List<OverlayHit> hits = [];
        for (var i = 0; i < 4; i++) hits.Add(new(bars ? new(8, top + i * row, size.Width - 16, row) : new(12 + i * (size.Width - 24) / 4, top, (size.Width - 24) / 4, row), slots[i].Tip));
        if (top > 0) hits.Add(new(new(0, 0, size.Width, top), EvidenceView.Text(Snapshot.Get("status"), "等待图像识别")));
        OverlayLayout layout = new(size, hits, new Data(palette, slots, bars, avatar, top, row, font.Height + 6, state, art));
        return bars && width is { } constrained ? ArrangeBars(layout, constrained) : layout;
    }
    internal static OverlayLayout ArrangeBars(OverlayLayout natural, double width)
    {
        // Horizontal stretching changes hit rectangles, not slot values, text metrics or height.
        var delta = width - natural.Size.Width;
        var hits = natural.Hits.Select(hit => hit with { Area = new(hit.Area.X, hit.Area.Y, hit.Area.Width + delta, hit.Area.Height) }).ToArray();
        return natural with { Size = new(width, natural.Size.Height), Hits = hits };
    }
    public override void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double dpi, AvatarCache avatars, double pixelScale)
    {
        var data = (Data)layout.Data!; var palette = data.Palette; palette.PixelScale = pixelScale;
        if (data.Art == "classic")
        {
            if (palette.Industrial) OverlayDrawing.Industrial(context, area, data.Top, borderless: palette.Borderless);
            if (data.Top > 0) Write(context, data.Status, new(12, 4, area.Width - 48, data.Top - 4), palette, dpi,
                brush: palette.Industrial ? Brush("#feef00") : palette["muted"]);
        }
        else Header(context, area, palette, dpi, data.Top, "连携 CD", data.Status);
        for (var i = 0; i < 4; i++)
        {
            var slot = data.Slots[i]; var rect = layout.Hits[i].Area;
            var dark = palette.Mode is "dark" or "transparent";
            var near = slot.Status == "cooldown" && slot.Seconds is >= 0 and <= 3;
            var color = slot.Inactive ? palette["muted"] : slot.Ready ? palette["ready"] :
                near && data.Art != "classic" ? Brush(dark ? "#ffdc56" : "#ac5e09") :
                data.Art == "contrast" && dark ? Brush("#8cdffc") : palette["accent"];
            var card = new Rect(rect.X + 2, rect.Y + 2, rect.Width - 4, rect.Height - 4);
            if (data.Art == "game") GameCard(context, card, color, slot.Ready, data.Bars);
            else if (slot.Ready)
                context.DrawRoundedRectangle(Alpha(color, data.Art == "contrast" ? .54 : .45),
                    Pen(color, data.Art == "contrast" ? 2.4 : 1.2), card, 4, 4);
            else if (data.Art != "classic")
                context.DrawRoundedRectangle(Alpha(palette["muted"], .09), Pen(Alpha(color, .44), 1), card, 4, 4);
            var icon = new Rect(data.Bars ? rect.Left + 4 : rect.Left + (rect.Width - data.Avatar) / 2,
                rect.Top + (data.Bars ? (rect.Height - data.Avatar) / 2 : 5), data.Avatar, data.Avatar);
            DrawIcon(context, avatars, dpi, data, icon, slot, i, color, near);
            var ink = palette[slot.Inactive ? "muted" : "foreground"];
            if (data.Bars)
            {
                var left = icon.Right + 10; var width = Math.Max(1, rect.Right - left - 8);
                var bold = data.Art != "classic";
                var size = bold ? 15 : 13;
                var labelWidth = Math.Min(width * .67, OverlayDrawing.Measure(slot.Label, palette, dpi, size, bold).Width + 8);
                Write(context, slot.Name, new(left, rect.Y, Math.Max(1, width - labelWidth - 6), data.Row / 2), palette, dpi, brush: ink);
                Write(context, slot.Label, new(left + width - labelWidth, rect.Y, labelWidth, data.Row / 2), palette, dpi, size,
                    slot.Ready ? ink : color, bold, TextAlignment.Right);
                var track = new Rect(left, rect.Y + data.Row / 2 + 3, width, data.Art == "contrast" ? 12 : 8);
                var radius = data.Art == "game" ? 0 : 3;
                context.DrawRoundedRectangle(Brush(palette.Mode == "transparent" ? "#88526074" : "#416e7d91"), null, track, radius, radius);
                context.DrawRoundedRectangle(color, null, new(track.X, track.Y, track.Width * (slot.Progress ?? 0), track.Height), radius, radius);
                if (data.Art == "game")
                {
                    var cut = Pen(palette.Mode == "transparent" ? Brush("#aa1b2633") : Alpha(palette["background"], .74), 1.5);
                    for (var j = 1; j < 10; j++)
                    {
                        var x = track.X + j * track.Width / 10;
                        context.DrawLine(cut, new(x + 1, track.Top), new(x - 1, track.Bottom));
                    }
                }
            }
            else
            {
                Write(context, slot.Name, new(rect.X + 3, icon.Bottom + 5, rect.Width - 6, data.LabelHeight), palette, dpi,
                    brush: ink, bold: data.Art == "contrast", align: TextAlignment.Center);
                Write(context, slot.Label, new(rect.X + 3, icon.Bottom + 5 + data.LabelHeight, rect.Width - 6, data.LabelHeight),
                    palette, dpi, brush: slot.Ready ? ink : color, bold: slot.Ready, align: TextAlignment.Center);
            }
            if (slot.Ready && Pulses.Phase(i, System.Diagnostics.Stopwatch.GetTimestamp()) is double phase)
            {
                // One short flash covers the whole cell, including its name and cooldown text.
                var flash = Brush(dark ? "#caffdf" : "#11934e");
                var fade = 1 - phase;
                context.DrawRoundedRectangle(Alpha(flash, .52 * fade), Pen(Alpha(flash, fade), 3.5), card, 4, 4);
            }
        }
    }

    private static void GameCard(OverlayDrawContext context, Rect card, Brush tint, bool ready, bool bars)
    {
        // Cropped corners leave room for the signal stripe without covering the portrait.
        var cut = Math.Min(8, card.Height * .15);
        var panel = new StreamGeometry();
        using (var path = panel.Open())
        {
            path.BeginFigure(new(card.Left, card.Top + cut), true, true);
            path.LineTo(new(card.Left + cut, card.Top), true, false);
            path.LineTo(card.TopRight, true, false);
            path.LineTo(new(card.Right, card.Bottom - cut), true, false);
            path.LineTo(new(card.Right - cut, card.Bottom), true, false);
            path.LineTo(card.BottomLeft, true, false);
        }
        panel.Freeze();
        context.DrawGeometry(Alpha(tint, ready ? .42 : .09), Pen(Alpha(tint, ready ? 1 : .44), 1), panel);
        var signal = Pen(tint, ready ? 3.5 : 2);
        if (bars) context.DrawLine(signal, new(card.Left, card.Top + cut), card.BottomLeft);
        else context.DrawLine(signal, card.BottomLeft, new(card.Right - cut, card.Bottom));
    }

    private static void DrawIcon(OverlayDrawContext context, AvatarCache avatars, double dpi, Data data, Rect icon,
        Slot slot, int index, Brush color, bool near)
    {
        var center = new Point(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
        var radius = icon.Width / 2;
        var palette = data.Palette;
        context.DrawEllipse(Brush("#4646505e"), Pen(color, slot.Ready ? 2.5 : 1.2), center, radius, radius);
        Portrait(context, avatars, slot.Key, icon, true, color, (index + 1).ToString(), palette, dpi, slot.Status == "dead");
        if (slot.Inactive || data.Art != "classic" && !slot.Ready)
            context.DrawEllipse(Brush(slot.Inactive ? "#8a0e131b" : near ? "#66061018" : "#ad061018"), null, center, radius, radius);
        if (slot.Status == "dead")
        {
            var pen = Pen(Brush("#ffdbc9"), 2.5);
            var a = radius * .47;
            context.DrawLine(pen, new(center.X - a, center.Y - a), new(center.X + a, center.Y + a));
            context.DrawLine(pen, new(center.X + a, center.Y - a), new(center.X - a, center.Y + a));
        }
        if (!data.Bars && slot.Progress is double progress)
        {
            var outline = Pen(color, data.Art == "contrast" ? 5 : 4);
            if (progress >= 1) context.DrawEllipse(null, outline, center, radius, radius);
            else if (progress > 0) context.DrawGeometry(null, outline, ProgressArc(icon, progress));
        }
        if (data.Art == "classic") return;
        if (slot.Status == "cooldown" && slot.Seconds is double remaining && icon.Width >= 38)
        {
            var text = remaining < 10 ? remaining.ToString("0.0") : Math.Ceiling(remaining).ToString("0");
            var size = Math.Min(32, icon.Width * .34 / palette.FontScale);
            Write(context, text, icon, palette, dpi, size, Brush(near ? "#ffea61" : "#ffffff"), true, TextAlignment.Center);
        }
        if (data.Art != "game" || !slot.Ready || icon.Width < 26) return;
        var y = icon.Bottom - 4;
        context.DrawEllipse(Brush("#142820"), Pen(color, 1.3), new(center.X, y), 6, 6);
        var mark = Pen(Brush("#aeffbf"), 1.65);
        context.DrawLine(mark, new(center.X - 3, y - .4), new(center.X - .5, y + 2));
        context.DrawLine(mark, new(center.X - .5, y + 2), new(center.X + 3, y - 2.5));
    }
    internal static StreamGeometry ProgressArc(Rect icon, double progress)
    {
        var angle = progress * 2 * Math.PI; var center = new Point(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
        // Same WPF arc and flattening tolerance, without a graph of mutable Freezables per slot/frame.
        StreamGeometry path = new();
        using (var writer = path.Open())
        {
            writer.BeginFigure(new(center.X, icon.Y), true, false);
            writer.ArcTo(new(center.X + icon.Width / 2 * Math.Sin(angle), center.Y - icon.Height / 2 * Math.Cos(angle)),
                new(icon.Width / 2, icon.Height / 2), 0, progress > .5, SweepDirection.Clockwise, true, false);
        }
        path.Freeze(); return path;
    }
}

internal sealed class UidOverlay : IOverlayModule
{
    private bool rounded;
    public string Type => "uid_mask";
    public bool Connected { get; set; } = true;
    public void Configure(EvidenceObject settings, EvidenceObject theme) => rounded = settings.Get("shape") is EvidenceText { Value: "rounded" };
    public bool Receive(EvidenceObject message) => false;
    public OverlayLayout Measure(double pixelsPerDip, double? width = null) => new(new(260, 36), []);
    public void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double pixelsPerDip, AvatarCache avatars, double pixelScale)
        => context.DrawRoundedRectangle(Brushes.Black, null, area, rounded ? 8 : 0, rounded ? 8 : 0);
}
