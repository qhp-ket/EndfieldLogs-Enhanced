using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed class DamageOverlay : IOverlayModule
{
    private sealed record Column(string Key, string Label, string Field);
    private sealed record Row(EvidenceObject Player, string Name, string Crit, string[] Cells, string[] Tips, EnergyStrip? Energy, RDamageSources? Sources);
    private sealed record LayoutData(OverlayPalette Palette, EvidenceObject Battle, Row[] Rows, Column[] Columns,
        double[] Widths, double NameWidth, double RowHeight, double Avatar, double Header, double Heading, double Footer, string Metric, string Status, Rect ReturnLive,
        string[] HeaderValues, double[] HeaderLabelHeights, double Maximum,
        double EnergyHeight, double EnergyWidth, double MaxEnergy);
    private static readonly string[] headerLabels = ["总伤害", "DPS", "战斗时间"], industrialHeaderLabels = ["团队 DMG", "团队 DPS", "战斗时间"];
    private static string MetricHeading(string metric) => metric == "total_rd" ? "角色 · rDMG 条" : "角色 · DMG 条";
    private static readonly Column[] columns = [new("damage", "DMG", "total_damage"), new("damage_rate", "DMG rate", "total_damage"),
        new("rdamage", "rDMG", "total_rd"), new("rdamage_rate", "rDMG rate", "total_rd")];
    private EvidenceObject settings = EvidenceView.Empty(), theme = EvidenceView.Empty(), message = EvidenceView.Empty();
    public string Type => "damage";
    public bool Connected { get; set; } = true;
    private bool recording;
    public void Configure(EvidenceObject settings, EvidenceObject theme) { this.settings = settings; this.theme = theme; }
    public bool Receive(EvidenceObject next)
    {
        if (next.Get("type") is EvidenceText { Value: "recording_state" })
        { var active = next.Get("recording") is EvidenceBoolean { Value: true }; var changedState = active != recording; recording = active; return changedState; }
        if (next.Get("type") is not EvidenceText { Value: "analysis_summary" }) return false;
        var changed = !EvidenceJson.PythonEquals(message.Get("snapshot"), next.Get("snapshot"))
            || !EvidenceJson.PythonEquals(message.Get("source"), next.Get("source")) || !EvidenceJson.PythonEquals(message.Get("error"), next.Get("error"));
        message = next; return changed;
    }
    internal static (bool History, bool Theory, string Mode, string Label) Source(EvidenceObject? frame)
    {
        var source = frame?.Get("source") as EvidenceObject;
        var history = source?.Get("mode") is EvidenceText { Value: "history" };
        var theory = history && frame?.Get("snapshot") is EvidenceObject snapshot &&
            snapshot.Get("battle") is EvidenceObject battle && battle.Get("axis_seconds") is not EvidenceNull;
        return (history, theory, theory ? "Endaxis 模拟" : history ? "历史记录" : "实时日志",
            history && !theory ? EvidenceView.Text(source!.Get("label")) : "");
    }

    public OverlayLayout Measure(double dpi, double? width = null)
    {
        var palette = new OverlayPalette(settings, theme); var industrial = palette.Industrial;
        var snapshot = message.Get("snapshot") as EvidenceObject ?? EvidenceView.Empty();
        var battle = snapshot.Get("battle") as EvidenceObject ?? EvidenceView.Empty();
        var metric = EvidenceView.Text(settings.Get("bar_mode")) == "dps" ? "total_damage" : "total_rd";
        var selected = settings.Get("columns") is EvidenceArray items ? items.Items.OfType<EvidenceText>().Select(text => text.Value).ToHashSet() : columns.Select(c => c.Key).ToHashSet();
        var shown = columns.Where(column => selected.Contains(column.Key)).ToArray();
        var normal = OverlayDrawing.Measure("角色", palette, dpi, industrial ? 15 : 13, industrial);
        var secondary = OverlayDrawing.Measure("CRIT", palette, dpi, industrial ? 10 : 13);
        var avatar = EvidenceView.Text(settings.Get("show_character_avatars")) == "off" ? 0 : 40 * Math.Clamp(OverlayDrawing.Parameter(settings, "avatar_size_percent", 100) / 100, .5, 3);
        var rowHeight = Math.Max(avatar + (industrial ? 6 : 10), normal.Height + secondary.Height + (industrial ? 8 : 10));
        var total = OverlayDrawing.Number(battle.Get("total_damage"));
        var rows = EvidenceView.Rows(snapshot.Get("participants")).OrderByDescending(p => OverlayDrawing.Number(p.Get(metric)) ?? 0).Select(player =>
        {
            var name = EvidenceView.Text(player.Get("character_name"), EvidenceView.Text(player.Get("character_key"), "未知角色"));
            var values = shown.Select(c =>
            {
                var number = OverlayDrawing.Number(player.Get(c.Field));
                return c.Key.EndsWith("_rate", StringComparison.Ordinal) ? number is { } n && total > 0 ? (n / total.Value * 100).ToString("N1") + "%" : "—" : OverlayDrawing.Format(player.Get(c.Field), compact: true);
            }).ToArray();
            var sources = BattleEvidence.Sources(player);
            var tip = ContributionBar.Tip(sources);
            var crit = OverlayDrawing.Number(player.Get("crit_rate"));
            return new Row(player, name, "CRIT " + (crit is null ? "—" : (crit * 100)?.ToString("N1") + "%"), values,
                shown.Select(c => c.Label + "：" + OverlayDrawing.Format(player.Get(c.Field), 2) +
                    (c.Field == "total_rd" ? tip : "")).ToArray(), EnergyStrip.Create(player, metric), sources);
        }).ToArray();
        var energy = rows.Select(row => row.Energy).OfType<EnergyStrip>().ToArray();
        var energyHeight = energy.Length == 0 ? 0 : Math.Max(14, OverlayDrawing.Measure("净技力", palette, dpi, 11).Height + 3);
        var energyWidth = energy.Select(item => OverlayDrawing.Measure(item.Label, palette, dpi, 11).Width + 4).DefaultIfEmpty().Max();
        var maxEnergy = energy.Select(item => item.Extent).DefaultIfEmpty().Max();
        rowHeight += energyHeight;
        // Reserve the percentage even for short names. A change in crit rate must not resize the window.
        var headingWidth = OverlayDrawing.Measure(MetricHeading(metric), palette, dpi).Width + 8;
        var critWidth = OverlayDrawing.Measure("CRIT 100.0%", palette, dpi, industrial ? 10 : 13).Width;
        var labelWidth = rows.Select(row => OverlayDrawing.Measure(row.Name, palette, dpi, industrial ? 15 : 13, industrial).Width)
            .Prepend(critWidth).Max();
        var nameWidth = Math.Clamp(Math.Max(headingWidth, labelWidth + avatar + 22), 130, 420);
        var widths = shown.Select((column, i) => Math.Max(80, Math.Max(OverlayDrawing.Measure(column.Label, palette, dpi).Width + 20,
            rows.Select(row => OverlayDrawing.Measure(row.Cells[i], palette, dpi, industrial ? 19 : 13, industrial, mono: industrial).Width + 20).DefaultIfEmpty(0).Max()))).ToArray();
        var duration = OverlayDrawing.Number(battle.Get("axis_seconds")) is { } seconds
            ? new EvidenceReal(seconds * 1000) : battle.Get("duration_ms");
        var headerValues = new[] { OverlayDrawing.Format(battle.Get("total_damage")), OverlayDrawing.Format(battle.Get("total_dps"), 1), OverlayDrawing.Clock(duration) };
        var hideTitle = settings.Get("_hide_title_bar") is EvidenceBoolean { Value: true };
        var headerCell = hideTitle ? 0 : Math.Max(headerValues.Select(value => OverlayDrawing.Measure(value, palette, dpi, industrial ? 30 : 20, true).Width).Max(), normal.Width + 32) + 16;
        var naturalWidth = Math.Max(Math.Max(320, energyWidth + 150), Math.Max(nameWidth + widths.Sum() + 24, headerCell * 3 + 48));
        var footerFont = industrial ? 10 : 13;
        var actionWidth = OverlayDrawing.Measure("返回实时", palette, dpi, footerFont, true).Width + 16;
        naturalWidth = Math.Max(naturalWidth, 48 + actionWidth + OverlayDrawing.Measure("未记录 · 历史记录", palette, dpi, footerFont).Width);
        var header = hideTitle ? 0 : Math.Max(industrial ? 60 : 68, normal.Height + OverlayDrawing.Measure("100", palette, dpi, industrial ? 30 : 20, true).Height + 20);
        var heading = normal.Height + 12; var footer = secondary.Height + (industrial ? 10 : 18);
        var height = header + heading + Math.Max(rowHeight * rows.Length, rowHeight) + footer;
        var quality = snapshot.Get("quality_summary") as EvidenceObject ?? snapshot.Get("snapshot_quality") as EvidenceObject ?? EvidenceView.Empty();
        var (history, theory, mode, label) = Source(message);
        var detail = message.Get("error") is not EvidenceNull ? "分析异常" : theory ? "本地估算" : snapshot.Fields.Count == 0 ? "等待战斗数据"
            : EvidenceView.Text(quality.Get("status")) switch { "verified" => "已验证", "provisional" => "暂定", "unavailable" => "证据不可用", _ => "质量未知" };
        var status = (recording ? "记录中" : "未记录") + " · " + mode + " · " + detail;
        if (!Connected) status += " / 连接断开";
        if (label.Length > 0 && label != mode) status += " · " + label;
        var qualityTip = theory ? "模拟数据，不应用实验性资源分配" :
            string.Join("\n", new[] { "rdps", "timing" }.Select(key => key + "：" + EvidenceView.Exact(quality.Get(key))));
        var action = history ? new Rect(naturalWidth - 10 - actionWidth, height - footer + 3, actionWidth, footer - 6) : Rect.Empty;
        var statusWidth = history ? action.Left - 4 : naturalWidth;
        List<OverlayHit> hits = [new(new(0, height - footer, statusWidth, footer), status + "\n" + qualityTip), new(new(0, 0, naturalWidth, hideTitle ? heading : header),
            $"总伤害 {OverlayDrawing.Format(battle.Get("total_damage"), 2)}\nDPS {OverlayDrawing.Format(battle.Get("total_dps"), 2)}\n时长 {OverlayDrawing.Clock(duration)}")];
        if (history) hits.Add(new(action, "切回实时日志，保留已选记录", OverlayAction.ReturnLive));
        for (var index = 0; index < rows.Length; index++)
        {
            var y = header + heading + index * rowHeight;
            var mainHeight = rowHeight - energyHeight;
            var hitHeight = energyHeight > 0 ? mainHeight - 3 : mainHeight;
            if (rows[index].Energy is { } strip) hits.Add(new(new(8, y + mainHeight - 3, naturalWidth - 16, energyHeight), strip.Tip));
            hits.Add(new(new(12, y, nameWidth, hitHeight), rows[index].Name + "\n" + rows[index].Crit + ContributionBar.Tip(rows[index].Sources)));
            var x = nameWidth + 12; for (var column = 0; column < widths.Length; column++) { hits.Add(new(new(x, y, widths[column], hitHeight), rows[index].Tips[column])); x += widths[column]; }
        }
        var labelHeights = (industrial ? industrialHeaderLabels : headerLabels).Select(label => OverlayDrawing.Measure(label, palette, dpi).Height + 8).ToArray();
        var maximum = rows.Select(row => OverlayDrawing.Number(row.Player.Get(metric)) ?? 0).DefaultIfEmpty(0).Max();
        return new(new(naturalWidth, height), hits, new LayoutData(palette, battle, rows, shown, widths, nameWidth, rowHeight, avatar, header, heading, footer, metric, status, action,
            headerValues, labelHeights, maximum, energyHeight, energyWidth, maxEnergy));
    }
    public void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double dpi, AvatarCache avatars, double pixelScale)
    {
        var data = (LayoutData)layout.Data!; var palette = data.Palette; palette.PixelScale = pixelScale; var industrial = palette.Industrial;
        if (industrial) OverlayDrawing.Industrial(context, area, data.Header, data.Footer);
        var third = (area.Width - 48) / 3;
        var labels = industrial ? industrialHeaderLabels : headerLabels;
        for (var i = 0; data.Header > 0 && i < 3; i++)
        {
            var x = 12 + i * third; var labelHeight = data.HeaderLabelHeights[i];
            OverlayDrawing.Write(context, labels[i], new(x, 4, third - 8, labelHeight), palette, dpi, brush: industrial ? OverlayDrawing.Brush("#bfb400") : palette["muted"]);
            OverlayDrawing.Write(context, data.HeaderValues[i], new(x, labelHeight + 2, third - 8, data.Header - labelHeight - 6), palette, dpi, industrial ? i == 2 ? 17 : 30 : 20,
                industrial ? Brushes.White : palette["foreground"], true, mono: industrial);
        }
        OverlayDrawing.Write(context, MetricHeading(data.Metric), new(12, data.Header, data.NameWidth, data.Heading), palette, dpi, brush: palette["muted"]);
        var left = data.NameWidth + 12;
        for (var i = 0; i < data.Columns.Length; i++)
        { OverlayDrawing.Write(context, data.Columns[i].Label, new(left, data.Header, data.Widths[i] - 8, data.Heading), palette, dpi, brush: palette["muted"], align: TextAlignment.Right); left += data.Widths[i]; }
        for (var i = 0; i < data.Rows.Length; i++)
        {
            var row = data.Rows[i]; var y = data.Header + data.Heading + i * data.RowHeight;
            if (industrial) context.DrawRectangle(OverlayDrawing.Brush("#d2ffffff"), OverlayDrawing.Pen(OverlayDrawing.Brush("#bba4ad"), .7), new(8, y, area.Width - 16, data.RowHeight - 3));
            var ratio = data.Maximum > 0 ? Math.Clamp((OverlayDrawing.Number(row.Player.Get(data.Metric)) ?? 0) / data.Maximum, 0, 1) : 0;
            Rect bar = new(8, y, (area.Width - 16) * ratio, data.RowHeight - 3);
            if (data.Metric == "total_rd" && row.Sources is { } sources)
                ContributionBar.Draw(context, bar, sources);
            else context.DrawRectangle(OverlayDrawing.Alpha(palette["accent"], data.Metric == "total_damage" ? .14 : .22), null, bar);
            var mainHeight = data.RowHeight - data.EnergyHeight;
            row.Energy?.Draw(context, new(12, y + mainHeight - 3, area.Width - 32, data.EnergyHeight),
                data.MaxEnergy, data.EnergyWidth, palette, dpi);
            left = 12;
            if (data.Avatar > 0)
            {
                OverlayDrawing.Portrait(context, avatars, EvidenceView.Text(row.Player.Get("character_key")), new(left, y + (mainHeight - data.Avatar) / 2, data.Avatar, data.Avatar), false, palette["muted"], "", palette, dpi);
                left += data.Avatar + 8;
            }
            OverlayDrawing.Write(context, row.Name, new(left, y + 3, Math.Max(1, data.NameWidth - (left - 12) - 8), mainHeight / 2), palette, dpi, industrial ? 15 : 13, bold: industrial);
            OverlayDrawing.Write(context, row.Crit, new(left, y + mainHeight / 2, Math.Max(1, data.NameWidth - (left - 12) - 8), mainHeight / 2 - 3), palette, dpi, industrial ? 10 : 13, palette["muted"]);
            left = data.NameWidth + 12;
            for (var j = 0; j < row.Cells.Length; j++)
            { OverlayDrawing.Write(context, row.Cells[j], new(left, y, data.Widths[j] - 8, mainHeight), palette, dpi, industrial ? 19 : 13, bold: industrial, align: TextAlignment.Right, mono: industrial); left += data.Widths[j]; }
        }
        if (data.Rows.Length == 0) OverlayDrawing.Write(context, "等待战斗数据", new(12, data.Header + data.Heading, area.Width - 24, data.RowHeight), palette, dpi, brush: palette["muted"]);
        context.DrawEllipse(OverlayDrawing.Brush(recording ? "#e34b55" : "#92969e"), null, new Point(15.5, area.Height - data.Footer / 2), 3.5, 3.5);
        var right = area.Width - 12;
        if (!data.ReturnLive.IsEmpty)
        {
            var button = data.ReturnLive;
            right = button.Left - 6;
            context.DrawRoundedRectangle(OverlayDrawing.Brush("#087589"), null, button, 4, 4);
            OverlayDrawing.Write(context, "返回实时", button, palette, dpi, industrial ? 10 : 13, Brushes.White,
                bold: true, align: TextAlignment.Center);
        }
        OverlayDrawing.Write(context, data.Status, new(25, area.Height - data.Footer, right - 25, data.Footer), palette, dpi,
            industrial ? 10 : 13, industrial ? palette["foreground"] : palette["muted"]);
    }
}
