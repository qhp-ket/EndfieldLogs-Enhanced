using EndfieldLogs.Core.Resources;
using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Overlays;

internal sealed partial class DamageOverlay : IOverlayModule
{
    private sealed record Column(string Key, string Label, string Field);
    private sealed record Row(EvidenceObject Player, string Name, string Crit, string[] Cells, string[] Tips, EnergyStrip? Energy, RDamageSources? Sources);
    private sealed record LayoutData(DamageGrid Grid, string[] HeaderValues, Row[] Rows, string Status, Rect ReturnLive,
        double Maximum, double MaxEnergy);
    private static readonly string[] headerLabels = ["总伤害", "DPS", "战斗时间"], industrialHeaderLabels = ["团队 DMG", "团队 DPS", "战斗时间"];
    private static string MetricHeading(string metric) => metric == "total_rd" ? "角色 · rDMG 条" : "角色 · DMG 条";
    private static readonly Column[] columns = [new("damage", "DMG", "total_damage"), new("damage_rate", "DMG rate", "total_damage"),
        new("rdamage", "rDMG", "total_rd"), new("rdamage_rate", "rDMG rate", "total_rd")];
    private EvidenceObject settings = EvidenceView.Empty(), theme = EvidenceView.Empty(), message = EvidenceView.Empty();
    public string Type => "damage";
    internal bool ResourceAttribution { get; set; }
    internal bool SelfAttribution { get; set; }
    internal bool SupportAttribution { get; set; }
    public bool Connected { get; set; } = true;
    private bool recording;
    public void Configure(EvidenceObject settings, EvidenceObject theme) { this.settings = settings; this.theme = theme; grid = null; }
    public bool Receive(EvidenceObject next)
    {
        if (next.Get("type") is EvidenceText { Value: "recording_state" })
        { var active = next.Get("recording") is EvidenceBoolean { Value: true }; var changedState = active != recording; recording = active; return changedState; }
        if (next.Get("type") is not EvidenceText { Value: "analysis_summary" }) return false;
        var changed = !SameView(message, next);
        message = next; return changed;
    }

    private bool SameView(EvidenceObject previous, EvidenceObject next)
    {
        if (!EvidenceJson.PythonEquals(previous.Get("source"), next.Get("source")) ||
            !EvidenceJson.PythonEquals(previous.Get("error"), next.Get("error"))) return false;
        if (previous.Get("snapshot") is not EvidenceObject before || next.Get("snapshot") is not EvidenceObject after)
            return EvidenceJson.PythonEquals(previous.Get("snapshot"), next.Get("snapshot"));
        if (ReferenceEquals(before, after)) return true;
        var experimental = (ResourceAttribution || SupportAttribution || SelfAttribution) && !Source(next).Theory;
        return (before.Fields.Count == 0) == (after.Fields.Count == 0)
            && EvidenceJson.PythonEquals(before.Get("battle"), after.Get("battle"))
            && EvidenceJson.PythonEquals(Participants(before, experimental), Participants(after, experimental))
            && EvidenceJson.PythonEquals(before.Get("quality_summary"), after.Get("quality_summary"))
            && EvidenceJson.PythonEquals(before.Get("snapshot_quality"), after.Get("snapshot_quality"));
    }

    private EvidenceValue Participants(EvidenceObject snapshot, bool experimental)
    {
        if (!experimental) return snapshot.Get("participants");
        var credits = snapshot.Get(AttributionView.Select(ResourceAttribution, SupportAttribution, SelfAttribution).Participants());
        // Before the first hit the summary has only the loadout's zero rows. Both views can share them.
        if (credits is EvidenceArray { Items.Count: > 0 } || snapshot.Get("battle") is not EvidenceObject battle ||
            OverlayDrawing.Number(battle.Get("total_damage")) != 0) return credits;
        return snapshot.Get("participants") is EvidenceArray { Items.Count: > 0 } roster &&
            roster.Items.All(item => item is EvidenceObject row && OverlayDrawing.Number(row.Get("hit_count")) == 0 &&
                OverlayDrawing.Number(row.Get("total_damage")) == 0 && OverlayDrawing.Number(row.Get("total_rd")) == 0)
            ? roster : credits;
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
        var sizes = MeasureGrid(dpi);
        var snapshot = message.Get("snapshot") as EvidenceObject ?? EvidenceView.Empty();
        var battle = snapshot.Get("battle") as EvidenceObject ?? EvidenceView.Empty();
        var metric = sizes.Metric;
        var total = OverlayDrawing.Number(battle.Get("total_damage"));
        var (history, theory, mode, label) = Source(message);
        var experimental = (ResourceAttribution || SupportAttribution || SelfAttribution) && !theory;
        var participants = Participants(snapshot, experimental);
        var rows = EvidenceView.Rows(participants).OrderByDescending(p => OverlayDrawing.Number(p.Get(metric)) ?? 0).Select(player =>
        {
            var name = EvidenceView.Text(player.Get("character_name"), EvidenceView.Text(player.Get("character_key"), "未知角色"));
            var values = sizes.Columns.Select(c =>
            {
                var number = OverlayDrawing.Number(player.Get(c.Field));
                return c.Key.EndsWith("_rate", StringComparison.Ordinal)
                    ? DamageNumbers.Percent(total > 0 ? number / total : null)
                    : DamageNumbers.Amount(number);
            }).ToArray();
            var sources = BattleEvidence.Sources(player);
            var tip = ContributionBar.Tip(sources);
            var crit = OverlayDrawing.Number(player.Get("crit_rate"));
            return new Row(player, name, "CRIT " + DamageNumbers.Percent(crit), values,
                sizes.Columns.Select(c => c.Label + "：" + OverlayDrawing.Format(player.Get(c.Field), 2) +
                    (c.Field == "total_rd" ? tip : "")).ToArray(), EnergyStrip.Create(player, metric), sources);
        }).ToArray();
        var duration = OverlayDrawing.Number(battle.Get("axis_seconds")) is { } seconds
            ? new EvidenceReal(seconds * 1000) : battle.Get("duration_ms");
        string[] headerValues = sizes.Header == 0 ? [] :
            [DamageNumbers.Amount(total), DamageNumbers.Amount(OverlayDrawing.Number(battle.Get("total_dps")), perSecond: true),
             OverlayDrawing.Clock(duration)];
        var height = sizes.Header + sizes.Heading + Math.Max(1, rows.Length) * sizes.RowHeight + sizes.Footer;
        var quality = snapshot.Get("quality_summary") as EvidenceObject ?? snapshot.Get("snapshot_quality") as EvidenceObject ?? EvidenceView.Empty();
        var detail = message.Get("error") is not EvidenceNull ? "分析异常" : theory ? "本地估算" : snapshot.Fields.Count == 0 || battle.Get("waiting_for_battle") is EvidenceBoolean { Value: true } ? "等待战斗数据"
            : experimental && participants is not EvidenceArray ? (SupportAttribution || SelfAttribution ? "等待贡献计算" : "等待附着贡献")
            : EvidenceView.Text(quality.Get("status")) switch { "verified" => "已验证", "provisional" => "暂定", "unavailable" => "证据不可用", _ => "质量未知" };
        var status = (recording ? "记录中" : "未记录") + " · " + mode + (experimental
            ? " · " + string.Join("＋", new[] { SupportAttribution ? "直伤" : null, ResourceAttribution ? "附着" : null,
                SelfAttribution ? "自拐" : null }.OfType<string>()) : "") + " · " + detail;
        if (!Connected) status += " / 连接断开";
        if (label.Length > 0 && label != mode) status += " · " + label;
        var qualityTip = theory ? "模拟数据，使用普通分配" :
            string.Join("\n", new[] { "rdps", "timing" }.Select(key => key + "：" + EvidenceView.Exact(quality.Get(key))));
        var action = history ? new Rect(sizes.Width - 10 - sizes.ActionWidth, height - sizes.Footer + 3,
            sizes.ActionWidth, sizes.Footer - 6) : Rect.Empty;
        var statusWidth = history ? action.Left - 4 : sizes.Width;
        List<OverlayHit> hits = [new(new(0, height - sizes.Footer, statusWidth, sizes.Footer), status + "\n" + qualityTip),
            new(new(0, 0, sizes.Width, sizes.Header == 0 ? sizes.Heading : sizes.Header),
                $"总伤害 {OverlayDrawing.Format(battle.Get("total_damage"), 2)}\nDPS {OverlayDrawing.Format(battle.Get("total_dps"), 2)}\n时长 {OverlayDrawing.Clock(duration)}")];
        if (history) hits.Add(new(action, "切回实时日志，保留已选记录", OverlayAction.ReturnLive));
        var maximum = 0d;
        var maxEnergy = 0d;
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            maximum = Math.Max(maximum, OverlayDrawing.Number(row.Player.Get(metric)) ?? 0);
            var y = sizes.Header + sizes.Heading + index * sizes.RowHeight;
            var hitHeight = sizes.RowHeight;
            if (row.Energy is { } strip)
            {
                maxEnergy = Math.Max(maxEnergy, strip.Extent);
                hitHeight -= sizes.EnergyHeight + 3;
                hits.Add(new(new(8, y + hitHeight, sizes.Width - 16, sizes.EnergyHeight), strip.Tip));
            }
            hits.Add(new(new(12, y, sizes.NameWidth, hitHeight), row.Name + "\n" + row.Crit + ContributionBar.Tip(row.Sources)));
            var x = sizes.NameWidth + 12;
            for (var column = 0; column < sizes.Widths.Length; column++)
            {
                hits.Add(new(new(x, y, sizes.Widths[column], hitHeight), row.Tips[column]));
                x += sizes.Widths[column];
            }
        }
        return new(new(sizes.Width, height), hits, new LayoutData(sizes, headerValues, rows, status, action, maximum, maxEnergy));
    }

    public void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double dpi, AvatarCache avatars, double pixelScale)
    {
        var frame = (LayoutData)layout.Data!; var data = frame.Grid;
        var palette = data.Palette; palette.PixelScale = pixelScale; var industrial = palette.Industrial;
        if (industrial) OverlayDrawing.Industrial(context, area, data.Header, data.Footer);
        var x = 12d;
        for (var i = 0; i < data.HeaderCells.Length; i++)
        {
            var cell = data.HeaderCells[i];
            OverlayDrawing.Write(context, cell.Label, new(x, 4, cell.Width - 8, cell.LabelHeight), palette, dpi, brush: industrial ? OverlayDrawing.Brush("#bfb400") : palette["muted"]);
            OverlayDrawing.Write(context, frame.HeaderValues[i], new(x, cell.LabelHeight + 2, cell.Width - 8, data.Header - cell.LabelHeight - 6), palette, dpi, cell.FontSize,
                industrial ? Brushes.White : palette["foreground"], true, mono: industrial);
            x += cell.Width;
        }
        OverlayDrawing.Write(context, MetricHeading(data.Metric), new(12, data.Header, data.NameWidth, data.Heading), palette, dpi, brush: palette["muted"]);
        var left = data.NameWidth + 12;
        for (var i = 0; i < data.Columns.Length; i++)
        { OverlayDrawing.Write(context, data.Columns[i].Label, new(left, data.Header, data.Widths[i] - 8, data.Heading), palette, dpi, brush: palette["muted"], align: TextAlignment.Right); left += data.Widths[i]; }
        for (var i = 0; i < frame.Rows.Length; i++)
        {
            var row = frame.Rows[i]; var y = data.Header + data.Heading + i * data.RowHeight;
            if (industrial) context.DrawRectangle(OverlayDrawing.Brush("#d2ffffff"), OverlayDrawing.Pen(OverlayDrawing.Brush("#bba4ad"), .7), new(8, y, area.Width - 16, data.RowHeight - 3));
            var ratio = frame.Maximum > 0 ? Math.Clamp((OverlayDrawing.Number(row.Player.Get(data.Metric)) ?? 0) / frame.Maximum, 0, 1) : 0;
            Rect bar = new(8, y, (area.Width - 16) * ratio, data.RowHeight - 3);
            if (data.Metric == "total_rd" && row.Sources is { } sources)
                ContributionBar.Draw(context, bar, sources);
            else context.DrawRectangle(OverlayDrawing.Alpha(palette["accent"], data.Metric == "total_damage" ? .14 : .22), null, bar);
            var mainHeight = data.RowHeight - data.EnergyHeight;
            row.Energy?.Draw(context, new(12, y + mainHeight - 3, area.Width - 32, data.EnergyHeight),
                frame.MaxEnergy, data.EnergyWidth, palette, dpi);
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
        if (frame.Rows.Length == 0) OverlayDrawing.Write(context, "等待战斗数据", new(12, data.Header + data.Heading, area.Width - 24, data.RowHeight), palette, dpi, brush: palette["muted"]);
        context.DrawEllipse(OverlayDrawing.Brush(recording ? "#e34b55" : "#92969e"), null, new Point(15.5, area.Height - data.Footer / 2), 3.5, 3.5);
        var right = area.Width - 12;
        if (!frame.ReturnLive.IsEmpty)
        {
            var button = frame.ReturnLive;
            right = button.Left - 6;
            context.DrawRoundedRectangle(OverlayDrawing.Brush("#087589"), null, button, 4, 4);
            OverlayDrawing.Write(context, "返回实时", button, palette, dpi, industrial ? 10 : 13, Brushes.White,
                bold: true, align: TextAlignment.Center);
        }
        OverlayDrawing.Write(context, frame.Status, new(25, area.Height - data.Footer, right - 25, data.Footer), palette, dpi,
            industrial ? 10 : 13, industrial ? palette["foreground"] : palette["muted"]);
    }
}
