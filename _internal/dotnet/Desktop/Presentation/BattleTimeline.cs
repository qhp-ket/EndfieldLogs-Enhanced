using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Core.Catalog;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed record TimelineMark(string Owner, string Lane, string Name, double Start, double End, IReadOnlyList<EvidenceObject> Evidence, TimelineSkill? Skill = null, BuffEpisode? Buff = null, EvidenceObject? FrameReference = null, TimelineBuff? Effect = null);

/// <summary>Paints report coordinates directly. Selection never modifies the underlying report.</summary>
internal sealed partial class BattleTimeline : FrameworkElement
{
    private readonly EvidenceObject snapshot;
    private readonly IReadOnlyList<TimelineMark> marks;
    private readonly Dictionary<string, string> names;
    private readonly Dictionary<string, int> ownerOrder;
    private readonly Dictionary<TimelineMark, double[]> damageTimes = new(ReferenceEqualityComparer.Instance);
    private readonly TimeReferenceVisual reference = new();
    private readonly ToolTip hoverTip = new() { Placement = PlacementMode.Relative, StaysOpen = true, IsHitTestVisible = false, MaxWidth = 600 };
    private readonly TextBlock hoverContent = new() { TextWrapping = TextWrapping.Wrap };
    private Window? hoverOwner;
    private void CloseHover(object? sender, EventArgs args) => hoverTip.IsOpen = false;
    // Keep decoration resources at their original painter positions. Changing selection updates
    // only the old/new block, without rebuilding report text, observations or hover indexes.
    private sealed record MarkDecoration(DrawingGroup Drawing, Rect Block, Rect Underline, Brush Fill, bool Buff, bool Fallback);
    private readonly Dictionary<TimelineMark, List<MarkDecoration>> decorations = [];
    internal int ContentRenderCount { get; private set; }
    internal Action<bool>? RenderingChanged { get; set; }
    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? reference : throw new ArgumentOutOfRangeException(nameof(index));
    private readonly List<(Rect Bounds, TimelineMark Mark)> hitAreas = [];
    private readonly List<(Rect Bounds, string Tooltip)> inputHitAreas = [];
    private readonly List<(Rect Bounds, string Tooltip)> labelHitAreas = [];
    private readonly List<(Rect Bounds, TimelineInputSpan Span)> inputSpans = [];
    private readonly List<(Rect Bounds, string Owner)> settingsAreas = [];
    private readonly List<(Rect Bounds, string Owner, string Lane)> expandAreas = [];
    private readonly HashSet<(string Owner, string Lane)> expanded = [];
    private EvidenceObject laneConfigs = EvidenceView.Empty();
    private sealed record Track(string Owner, string Id, string Name, bool Buff, IReadOnlyList<(TimelineMark Mark, int Row)> Placements, int Rows)
    {
        internal string? Explanation;
        internal TimelineIntervalIndex<(TimelineMark Mark, int Row)>? Index;
    }
    private readonly List<(TimelineMark Mark, int Row)> visiblePlacements = [];
    private (string Owner, string Lane)[]? laneRows;
    private EvidenceObject input = EvidenceView.Empty();
    private readonly Typeface typeface = new("Microsoft YaHei UI");
    private TimelineMark? selected;
    private string filter = "";
    private bool frames;
    private double zoom = 1, rowScale = 1;
    private double Labels = 310;
    private double Header => Math.Max(30, 22 * fontScale + 8);
    private const double Row = 32;
    private IReadOnlyList<Track>? trackCache;
    private TimelineInputLayout? inputLayout;
    public event Action<IReadOnlyList<EvidenceObject>>? Selected;
    internal event Action<IReadOnlyList<TimelineMark>>? MarksSelected;
    internal event Action? SkillDetailsRequested;
    internal event Action<string>? LaneSettingsRequested;
    internal IReadOnlyList<TimelineMark> Marks => marks;
    internal IReadOnlyList<TimelineSkillOption> SkillOptions(string owner) => TimelineSkills.Options(marks.Select(mark => mark.Skill).OfType<TimelineSkill>(), owner);
    private bool IsTheory => snapshot.Get("axis_sp") is EvidenceArray;
    internal IReadOnlyList<TimelineSkillLane> RoleLanes(string owner) => TimelineSkills.Resolve(SkillOptions(owner), owner, laneConfigs.Get(owner));
    internal IReadOnlyList<(string Owner, string Lane)> VisibleRows => Lanes();
    internal IReadOnlyList<(Rect Bounds, string Owner)> SettingsAreas => settingsAreas;
    internal IReadOnlyList<(Rect Bounds, TimelineInputSpan Span)> InputSpans => inputSpans;
    internal TimelineInputLayout InputLayout => inputLayout ??= TimelineInputs.Layout(input, Lanes(), filter);
    internal double Duration { get; }
    internal int BuffChangeMarkers { get; private set; }
    internal bool ShowFrameReference { get; private set; }
    internal IReadOnlyList<(Rect Bounds, TimelineMark Mark)> MarkAreas => hitAreas;
    internal (double Start, double End) DisplayBounds(TimelineMark mark) => ShowFrameReference && mark.FrameReference is { } rule && BattleEvidence.Number(rule.Get("anchor_ms")) is { } anchor && BattleEvidence.Number(rule.Get("end_ms")) is { } end ? (anchor, end) : (mark.Start, mark.End);
    internal void SetFrameReference(bool visible)
    { ShowFrameReference = visible; trackCache = null; inputLayout = null; InvalidateMeasure(); InvalidateVisual(); }
    public BattleTimeline(EvidenceObject snapshot, EvidenceObject? energyRules = null, ResourceFiles? resources = null)
    {
        AddVisualChild(reference);
        this.snapshot = snapshot; names = BattleEvidence.Squad(snapshot).ToDictionary(row => EvidenceView.Text(row.Get("character_key")), row => EvidenceView.Text(row.Get("character_name")), StringComparer.Ordinal);
        ownerOrder = names.Keys.Select((owner, index) => (owner, index)).ToDictionary(item => item.owner, item => item.index, StringComparer.Ordinal);
        Duration = Math.Max(1, EvidenceView.Number((snapshot.Get("battle") as EvidenceObject)?.Get("duration_ms")) ?? 1);
        (Energy, energyChanges) = EnergyCurve.Build(snapshot, energyRules);
        hasHeavyExecution = energyChanges.Any(c => c.Kind == "heavy_execution");
        Control = EnergyObservations.Control(snapshot);
        Enemies = EnemyObservations.Build(snapshot);
        marks = BuildMarks(snapshot, names.Keys.ToHashSet(StringComparer.Ordinal), resources, SkillFrameReference.Rules(resources)); ClipToBounds = true; Focusable = true;
        IndexBuffs();
        hoverTip.PlacementTarget = this; hoverTip.Content = hoverContent;
        MouseMove += Hover; MouseLeave += (_, _) => { hoverTip.IsOpen = false; SetReference(null); ReferenceChanged?.Invoke(null); };
        Loaded += (_, _) => { hoverOwner = Window.GetWindow(this); if (hoverOwner is not null) hoverOwner.Deactivated += CloseHover; };
        Unloaded += (_, _) => { hoverTip.IsOpen = false; if (hoverOwner is not null) hoverOwner.Deactivated -= CloseHover; hoverOwner = null; };
        MouseLeftButtonDown += (_, args) =>
        {
            hoverTip.IsOpen = false;
            var point = args.GetPosition(this);
            if (OnColumnDivider(point)) { BeginLabelResize(point); args.Handled = true; return; }
            ClickAt(point, args.ClickCount);
        };
        MouseLeftButtonUp += (_, args) => { if (resizingLabels) { resizingLabels = false; ReleaseMouseCapture(); args.Handled = true; } };
        LostMouseCapture += (_, _) => resizingLabels = false;
        SizeChanged += (_, _) => InvalidateVisual();
    }
    internal bool OnColumnDivider(Point point) => point.Y >= 0 && point.Y < ActualHeight && Math.Abs(point.X - viewportX - Labels) <= 4;

    internal void ClickAt(Point point, int clickCount)
    {
        if (point.Y < HeaderBottom || ClickBuffButton(point)) return;
        var settings = settingsAreas.FirstOrDefault(area => area.Bounds.Contains(point));
        if (settings.Owner is not null) { LaneSettingsRequested?.Invoke(settings.Owner); return; }
        var expansion = expandAreas.FirstOrDefault(area => area.Bounds.Contains(point));
        if (expansion.Owner is not null) { ToggleLane(expansion.Owner, expansion.Lane); return; }
        if (point.X >= viewportX + Labels) SelectAt(point, clickCount);
    }

    internal void SelectAt(Point point, int clickCount)
    {
        var found = MarksAt(point);
        if (found.Length == 0) return;
        SelectMarks(found);
        if (clickCount == 2 && found.Any(mark => mark.Skill != null)) SkillDetailsRequested?.Invoke();
    }
    internal void SelectMarks(IReadOnlyList<TimelineMark> found)
    {
        if (found.Count == 0) return;
        var previous = selected; selected = found[0];
        if (previous != selected)
        {
            UpdateDecorations(previous, false); UpdateDecorations(selected, true);
        }
        Selected?.Invoke(found.SelectMany(mark => mark.Evidence).Distinct().ToArray()); MarksSelected?.Invoke(found);
    }
    private void UpdateDecorations(TimelineMark? mark, bool active)
    {
        if (mark is not null && decorations.TryGetValue(mark, out var entries))
            foreach (var entry in entries) PaintDecoration(entry, active);
    }
    private void PaintDecoration(MarkDecoration entry, bool active)
    {
        using var dc = entry.Drawing.Open();
        var rectangle = entry.Block;
        if (!rectangle.IsEmpty)
        {
            var border = active ? entry.Fallback ? selectedFallbackPen : selectedMarkPen : entry.Fallback ? fallbackMarkPen : normalMarkPen;
            if (entry.Buff) dc.DrawRectangle(entry.Fill, entry.Fill == comboBand && !active ? null : border, rectangle);
            else dc.DrawRoundedRectangle(entry.Fill, border, rectangle, 3, 3);
        }
        if (!entry.Underline.IsEmpty) dc.DrawLine(active ? selectedRangePen : originalRangePen, entry.Underline.TopLeft, entry.Underline.TopRight);
        if (active && !rectangle.IsEmpty && rectangle.Width > 10 && rectangle.Height > 8)
            dc.DrawRectangle(null, selectedInsetPen, new Rect(rectangle.X + 3, rectangle.Y + 3, rectangle.Width - 6, rectangle.Height - 6));
    }
    private static IReadOnlyList<TimelineMark> BuildMarks(EvidenceObject report, IReadOnlySet<string> owners, ResourceFiles? resources, EvidenceObject frameRules)
    {
        List<TimelineMark> result = [];
        foreach (var skill in TimelineSkills.Build(report)) result.Add(new(skill.Owner, skill.Cast is null ? "命中" : "施放", skill.Name.Contains('_') ? skill.Category : skill.Name, skill.Start, skill.End,
            skill.Cast is null ? skill.Events : [skill.Cast, .. skill.Events], skill,
            FrameReference: report.Get("axis_sp") is EvidenceArray ? null : SkillFrameReference.For(skill, frameRules)));
        foreach (var effect in TimelineBuffs.Build(report, resources))
        {
            var episode = effect.Episode;
            var key = episode.Key;
            var enemy = EvidenceView.Text(episode.Evidence[0].Get("target_enemy_key")).Length > 0;
            var target = EvidenceView.Text(episode.Evidence[0].Get("target_player_key"));
            if (!owners.Contains(target)) target = key.TargetCharacter;
            var owner = enemy ? EnemyGroup : owners.Contains(target) ? target : key.SourceCharacter;
            if (!enemy && !owners.Contains(owner)) continue;
            result.Add(new(owner, "BUFF", effect.Label, episode.Start, episode.End, episode.Evidence, Buff: episode, Effect: effect));
        }
        return result.OrderBy(mark => mark.Start).ToArray();
    }
    internal void Configure(string character, bool? showBuffs, double timeZoom, double graphScale, bool useFrames)
    {
        if (zoom != timeZoom) fittedWidth = null;
        if (showBuffs.HasValue)
        {
            openedBuffs.Clear();
            if (showBuffs.Value) openedBuffs.UnionWith(buffTracks.Keys);
        }
        filter = character; zoom = timeZoom; rowScale = graphScale; frames = useFrames;
        trackCache = null; inputLayout = null; InvalidateMeasure(); InvalidateVisual();
    }
    internal void SetInputEvidence(EvidenceObject value)
    { input = value; inputLayout = null; InvalidateMeasure(); InvalidateVisual(); }
    internal void SetLaneConfigs(EvidenceObject value) { laneConfigs = value; trackCache = null; inputLayout = null; InvalidateMeasure(); InvalidateVisual(); }
    internal void ToggleLane(string owner, string lane)
    { if (!expanded.Add((owner, lane))) expanded.Remove((owner, lane)); trackCache = null; inputLayout = null; InvalidateMeasure(); InvalidateVisual(); }
    private TimelineMark[] Visible() => marks.Where(mark => (filter.Length == 0 || mark.Owner == filter) && mark.Skill != null).ToArray();
    private IReadOnlyList<Track> Tracks()
    {
        if (trackCache is not null) return trackCache;
        laneRows = null; List<Track> tracks = []; var visible = Visible();
        var pixelsPerMs = Math.Max(1, Math.Max(ContentWidth, viewportWidth) - Labels - 10) / Duration;
        foreach (var owner in names.Keys.Where(owner => filter.Length == 0 || filter == owner))
        {
            foreach (var lane in RoleLanes(owner))
            {
                var members = lane.Skills.ToHashSet(StringComparer.Ordinal); var group = visible.Where(mark => mark.Owner == owner && mark.Skill is not null && members.Contains(mark.Skill.Key)).OrderBy(mark => mark.Start).ToArray();
                if (group.Length == 0) continue;
                List<double> edges = []; List<(TimelineMark, int)> placements = [];
                foreach (var mark in group)
                {
                    var bounds = DisplayBounds(mark); var start = bounds.Start * pixelsPerMs; var end = Math.Max(bounds.End * pixelsPerMs, start + 4);
                    var row = expanded.Contains((owner, lane.Id)) ? edges.FindIndex(edge => edge + 2 <= start) : 0;
                    if (row < 0) row = edges.Count;
                    if (row == edges.Count) edges.Add(end); else edges[row] = Math.Max(edges[row], end);
                    placements.Add((mark, row));
                }
                tracks.Add(new(owner, lane.Id, lane.Name, false, placements, Math.Max(1, edges.Count)));
            }
            if (!tracks.Any(track => track.Owner == owner))
                tracks.Add(new(owner, "empty", SkillOptions(owner).Count > 0 ? "未选择技能" : "无技能记录", false, [], 1));
            AddBuffs(tracks, owner);
        }
        if (buffTracks.ContainsKey(EnemyGroup))
        {
            tracks.Add(new(EnemyGroup, "enemy", "敌方 BUFF", false, [], 1));
            AddBuffs(tracks, EnemyGroup);
        }
        BuildComboBands(tracks);
        return trackCache = tracks;
    }
    private (string Owner, string Lane)[] Lanes()
    {
        var tracks = Tracks();
        return laneRows ??= tracks.SelectMany(track => Enumerable.Repeat((track.Owner, track.Id), track.Rows)).ToArray();
    }
    private IReadOnlyList<(TimelineMark Mark, int Row)> VisiblePlacements(Track track, double pixelsPerMs)
    {
        if (viewportWidth <= 0) return track.Placements;
        track.Index ??= new(track.Placements, placement =>
        {
            var mark = placement.Mark; var range = DisplayBounds(mark);
            var start = Math.Min(range.Start, mark.Start); var end = Math.Max(range.End, mark.End);
            foreach (var time in DamageTimes(mark)) { start = Math.Min(start, time); end = Math.Max(end, time); }
            if (mark.Buff is { } buff) foreach (var state in buff.States)
            { start = Math.Min(start, state.Start); end = Math.Max(end, state.Start); }
            return (start, end);
        });
        var margin = 4 + 3.5 * rowScale;
        track.Index.Query((viewportX - margin) / pixelsPerMs, (viewportX + viewportWidth - Labels + margin) / pixelsPerMs, visiblePlacements);
        return visiblePlacements;
    }
    private double[] DamageTimes(TimelineMark mark)
    {
        if (damageTimes.TryGetValue(mark, out var times)) return times;
        return damageTimes[mark] = mark.Evidence.Where(row => EvidenceView.Text(row.Get("event_type")) == "damage")
            .Select(row => EvidenceView.Number(row.Get("ts_ms_from_start"))).OfType<double>().ToArray();
    }
    protected override Size MeasureOverride(Size availableSize) => new(ContentWidth, Header + Math.Max(1, Lanes().Length + ObservationRows + (InputLayout.ExtraRow ? 1 : 0)) * RowHeight);
    private void Text(DrawingContext dc, string value, Point at, Brush brush, double size = 14, double width = double.PositiveInfinity)
    {
        if (collectLabels && at.X < Labels) { labelText.Add((value, at, brush, size, width)); return; }
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; var key = (value, size * fontScale, width, brush, dpi);
        if (!textCache.TryGetValue(key, out var text))
        {
            text = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size * fontScale, brush, dpi);
            if (double.IsFinite(width)) { text.MaxTextWidth = Math.Max(1, width); text.Trimming = TextTrimming.CharacterEllipsis; text.MaxLineCount = 1; }
            if (textCache.Count >= 1024) textCache.Clear(); textCache[key] = text;
        }
        dc.DrawText(text, at);
    }
    protected override void OnRender(DrawingContext dc)
    {
        RenderingChanged?.Invoke(true);
        ContentRenderCount++;
        base.OnRender(dc); decorations.Clear(); hitAreas.Clear(); inputHitAreas.Clear(); labelHitAreas.Clear(); inputSpans.Clear(); buffButtons.Clear(); settingsAreas.Clear(); expandAreas.Clear(); labelText.Clear(); collectLabels = true; BuffChangeMarkers = 0; var lanes = Lanes(); var tracks = Tracks(); var ink = Ink;
        dc.DrawRectangle(CanvasBackground, null, new Rect(RenderSize));
        var width = Math.Max(1, ActualWidth - Labels - 10); double X(double stamp) => Labels + stamp / Duration * width;
        var rowHeight = RowHeight; var grid = gridPen;
        var step = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, Duration / 1000 / Math.Max(1, width / 90)))));
        while (step * width / (Duration / 1000) < 70 * fontScale) step *= 2;
        List<(double Stamp, double X)> ticks = [];
        var tickMs = step * 1000;
        var firstTick = viewportWidth > 0 ? Math.Max(0, Math.Floor(viewportX / width * Duration / tickMs) * tickMs) : 0;
        var lastTick = viewportWidth > 0 ? Math.Min(Duration, Math.Ceiling((viewportX + viewportWidth - Labels) / width * Duration / tickMs) * tickMs) : Duration;
        for (var stamp = firstTick; stamp <= lastTick; stamp += tickMs)
        {
            var x = X(stamp); dc.DrawLine(grid, new Point(x, Header), new Point(x, ActualHeight));
            ticks.Add((stamp, x));
        }
        var index = 0;
        for (var trackIndex = 0; trackIndex < tracks.Count; trackIndex++)
        {
            var track = tracks[trackIndex];
            var y = Header + index * rowHeight; var trackHeight = track.Rows * rowHeight;
            if (!VisibleY(y, y + trackHeight)) { index += track.Rows; continue; }
            if (ownerOrder.GetValueOrDefault(track.Owner) % 2 == 0) dc.DrawRectangle(trackTint, null, new Rect(0, y, ActualWidth, trackHeight));
            dc.DrawLine(grid, new Point(CharacterWidth, y + trackHeight), new Point(ActualWidth, y + trackHeight));
            if (track.Buff)
            {
                dc.DrawRectangle(buffTint, null, new(Labels, y, Math.Max(0, ActualWidth - Labels), trackHeight));
                dc.DrawLine(grid, new(Labels, y), new(ActualWidth, y));
                dc.DrawLine(grid, new(ActualWidth - .5, y), new(ActualWidth - .5, y + trackHeight));
                var explanation = Explanation(track);
                labelHitAreas.Add((new(viewportX, y, Labels, trackHeight), explanation));
                Text(dc, track.Name, new(19, y + (rowHeight - 17 * fontScale) / 2), ink, 13, Labels - 26);
            }
            else if (track.Owner != EnemyGroup)
            {
                var canExpand = track.Id != "empty";
                var prefix = !canExpand ? "" : expanded.Contains((track.Owner, track.Id)) ? "▾ " : "▸ ";
                Text(dc, prefix + track.Name, new(CharacterWidth + 5, y + (rowHeight - 18 * fontScale) / 2), ink, width: Labels - CharacterWidth - 8);
                if (canExpand) expandAreas.Add((new(viewportX + CharacterWidth + 1, y, Labels - CharacterWidth - 1, rowHeight), track.Owner, track.Id));
            }
            foreach (var (mark, subrow) in VisiblePlacements(track, width / Duration))
            {
                var markY = y + subrow * rowHeight;
                if (!VisibleY(markY, markY + rowHeight)) continue;
                var bounds = DisplayBounds(mark); var fallback = ShowFrameReference && mark.FrameReference is { } frameRule && BattleEvidence.Number(frameRule.Get("end_ms")) is not null;
                var left = X(bounds.Start);
                var extent = X(bounds.End) - left;
                // Give narrow blocks a click target without painting pending stacks into the cast.
                var rectangle = new Rect(left, markY + 5, mark.Effect?.IsCombo == true ? Math.Max(0, extent) : Math.Max(4, extent), rowHeight - 10);
                var visibleBlock = VisibleX(rectangle.Left, rectangle.Right);
                var fill = mark.Effect is { } effect ? BuffFill(effect.Kind) : SkillFill(mark.Skill?.Category);
                if (visibleBlock)
                {
                    var hit = rectangle; hit.Inflate(3, 1); hitAreas.Add((hit, mark));
                }
                var visibleUnderline = Rect.Empty;
                if (fallback)
                {
                    var underline = new Rect(X(mark.Start), markY + rowHeight - 4, Math.Max(4, X(mark.End) - X(mark.Start)), 3);
                    if (VisibleX(underline.Left, underline.Right))
                    { visibleUnderline = underline; hitAreas.Add((underline, mark)); }
                }
                if (visibleBlock || !visibleUnderline.IsEmpty)
                {
                    MarkDecoration entry = new(new DrawingGroup(), visibleBlock ? rectangle : Rect.Empty, visibleUnderline, fill, mark.Buff is not null, fallback);
                    if (!decorations.TryGetValue(mark, out var entries)) decorations[mark] = entries = [];
                    entries.Add(entry); PaintDecoration(entry, mark == selected); dc.DrawDrawing(entry.Drawing);
                }
                if (visibleBlock && rectangle.Width > 30 && mark.Buff == null)
                    Text(dc, mark.Name, new Point(rectangle.X + 4, rectangle.Y + 3), Brushes.Black, 13 * rowScale, width: rectangle.Width - 8);
                if (mark.Effect is { IsCombo: true })
                {
                    dc.DrawLine(comboSpentPen, new(X(mark.End), rectangle.Top), new(X(mark.End), rectangle.Bottom));
                    inputHitAreas.Add((new(X(mark.End) - 2, rectangle.Top, 4, rectangle.Height),
                        $"{BattleDetails.Time(mark.End, frames)} · 消耗全部连击"));
                }
                if (mark.Buff is { } stateful)
                {
                    System.Numerics.BigInteger? previous = 0;
                    foreach (var state in stateful.States)
                    {
                        var span = X(state.End) - X(state.Start);
                        if (state.Stacks is { } count && count > 1 && span > 43 * fontScale)
                            Text(dc, $"{count} 层", new(X(state.Start) + 6, markY + (rowHeight - 17 * fontScale) / 2), Brushes.Black, 12);
                        if (state.Stacks is { } stacks && previous is { } before && stacks != before)
                        {
                            var center = new Point(X(state.Start), rectangle.Y + rectangle.Height / 2); var radius = 3.5 * rowScale;
                            if (!VisibleX(center.X - radius, center.X + radius)) { previous = state.Stacks; continue; }
                            dc.DrawEllipse(Brushes.DodgerBlue, buffPointPen, center, radius, radius); BuffChangeMarkers++;
                            inputHitAreas.Add((new Rect(center.X - radius, center.Y - radius, 2 * radius, 2 * radius), $"{state.Start / 1000:F3}s · 层数 {before} → {stacks}\n" + BuffDisplay.StateText(stateful.States, state.Start)));
                        }
                        previous = state.Stacks;
                    }
                }
                foreach (var stamp in DamageTimes(mark))
                {
                    var x = X(stamp); if (!VisibleX(x, x)) continue;
                    dc.DrawLine(damageHitPen, new Point(x, markY + rowHeight - 10), new Point(x, markY + rowHeight - 3));
                    hitAreas.Add((new Rect(x - 3, markY + rowHeight - 11, 6, 9), mark));
                }
            }
            index += track.Rows;
        }
        DrawComboBands(dc, rowHeight, X);
        var inputs = InputLayout;
        DrawObservations(dc, Header + lanes.Length * rowHeight, rowHeight, X);
        DrawPoise(dc, Header + (lanes.Length + EnergyRows) * rowHeight, rowHeight, X);
        if (inputs.ExtraRow)
        {
            var y = Header + (lanes.Length + ObservationRows) * rowHeight; Text(dc, "输入证据", new Point(12, y + 7), ink);
            dc.DrawLine(grid, new Point(0, y + rowHeight), new Point(ActualWidth, y + rowHeight));
        }
        DrawInputs(dc, inputs, lanes.Length, rowHeight, X);
        if (lanes.Length == 0 && !inputs.ExtraRow && ObservationRows == 0) Text(dc, "没有对应的施放或命中证据", new Point(12, Header + 8), ink);
        collectLabels = false; DrawPinnedLabels(dc, ticks, tracks, rowHeight); UpdateReference();
        RenderingChanged?.Invoke(false);
    }
    private void Hover(object sender, MouseEventArgs args)
    {
        var point = args.GetPosition(this);
        if (resizingLabels) { ResizeLabels(resizeStartWidth + point.X - resizeStartX); return; }
        var onDivider = OnColumnDivider(point);
        if (dividerHovered != onDivider) { dividerHovered = onDivider; InvalidateVisual(); }
        Cursor = onDivider ? Cursors.SizeWE : buffButtons.Any(area => area.Bounds.Contains(point)) || settingsAreas.Any(area => area.Bounds.Contains(point)) || expandAreas.Any(area => area.Bounds.Contains(point)) ? Cursors.Hand : Cursors.Arrow;
        var stamp = point.X >= viewportX + Labels ? Math.Clamp((point.X - Labels) / Math.Max(1, ActualWidth - Labels - 10), 0, 1) * Duration : (double?)null;
        SetReference(stamp); ReferenceChanged?.Invoke(stamp);
        var text = HoverText(point);
        hoverContent.Text = text; hoverTip.HorizontalOffset = point.X + 14; hoverTip.VerticalOffset = point.Y + 18;
        hoverTip.IsOpen = !string.IsNullOrEmpty(text);
    }
    internal TimelineMark[] MarksAt(Point point)
    {
        foreach (var band in comboBandHits)
            if (band.Bounds.Contains(point)) return [band.Mark];
        return hitAreas.Where(area => area.Bounds.Contains(point)).Select(area => area.Mark).Distinct().ToArray();
    }
    internal double HeaderBottom => StickyHeaderTop + Header;
    internal void DismissHover() { hoverTip.IsOpen = false; SetReference(null); ReferenceChanged?.Invoke(null); }
    internal string HoverText(Point point) => ReadableHint(Hint(point));
    private static string ReadableHint(string value) =>
        System.Text.RegularExpressions.Regex.Replace(value, @"[a-zA-Z0-9]+(?:_[a-zA-Z0-9]+)+", "");
    private string Hint(Point point)
    {
        if (OnColumnDivider(point)) return "拖动调整角色与轨道列宽";
        if (point.Y < HeaderBottom && point.X < viewportX + Labels) return "";
        foreach (var button in buffButtons)
            if (button.Bounds.Contains(point)) return button.Options ? "选择显示的 BUFF 行"
                : button.Owner == EnemyGroup ? "展开／收起敌方 BUFF" : "展开／收起 BUFF";
        if (settingsAreas.Any(area => area.Bounds.Contains(point))) return "配置此角色的技能轨道";
        if (expandAreas.Any(area => area.Bounds.Contains(point))) return "展开／合并重叠技能块";
        if (point.X < viewportX + Labels) return string.Join("\n", labelHitAreas.Where(area => area.Bounds.Contains(point)).Select(area => area.Tooltip));
        var stamp = Math.Clamp((point.X - Labels) / Math.Max(1, ActualWidth - Labels - 10), 0, 1) * Duration;
        var timeLabel = "当前位置：" + BattleDetails.Time(stamp, frames);
        if (point.Y < StickyHeaderTop + Header) return timeLabel;
        var descriptions = MarksAt(point).Select(mark => MarkHint(mark, stamp))
            .Concat(labelHitAreas.Where(area => area.Bounds.Contains(point)).Select(area => area.Tooltip))
            .Concat(inputHitAreas.Where(area => area.Bounds.Contains(point)).Select(area => area.Tooltip))
            .Concat(ObservationTooltip(point) is { Length: > 0 } observation ? [observation] : []).ToArray();
        return timeLabel + (descriptions.Length == 0 ? "" : "\n\n" + string.Join("\n\n", descriptions));
    }
}
