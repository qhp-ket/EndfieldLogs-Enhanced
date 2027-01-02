using System.Windows;
using System.Windows.Media;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleTimeline
{
    private sealed record ComboRange(double Start, double End, int FirstRow, int LastRow, TimelineMark Mark, string Hint);
    private readonly List<ComboRange> comboRanges = [];
    private readonly List<(Rect Bounds, TimelineMark Mark)> comboBandHits = [];
    internal IReadOnlyList<(Rect Bounds, TimelineMark Mark)> ComboBandHits => comboBandHits;
    internal TimelineMark? SelectedMark => selected;

    // Only visible providers contribute rows to the shared cast band. Match the exact
    // skill template, recipient and start time, never the closest damage event.
    private void BuildComboBands(IReadOnlyList<Track> tracks)
    {
        comboRanges.Clear();
        List<(TimelineMark Mark, int Row)> grants = [];
        int row = 0;
        foreach (var track in tracks)
        {
            if (track.Buff)
                foreach (var placement in track.Placements)
                    if (placement.Mark.Effect is { EnhancedUntil: not null })
                        grants.Add((placement.Mark, row));
            row += track.Rows;
        }
        if (grants.Count == 0) return;
        var casts = marks.Where(m => m.Skill != null).ToLookup(m => (m.Owner, m.Start, m.Skill!.RawSkill));
        foreach (var group in grants.GroupBy(x => (x.Mark.Owner, Start: x.Mark.End, x.Mark.Effect!.CastKey)))
        {
            var first = group.First().Mark;
            var end = first.Effect!.EnhancedUntil!.Value;
            if (end <= group.Key.Start) continue;
            var cast = casts[group.Key].FirstOrDefault();
            var sources = string.Join("\n", group.Select(x => $"{x.Mark.Effect!.Description} × {x.Mark.Buff!.States.Count}"));
            comboRanges.Add(new(group.Key.Start, end, group.Min(x => x.Row), group.Max(x => x.Row),
                cast ?? first, $"连击增伤 · {first.Effect.EnhancedSkill}\n{sources}"));
        }
    }

    private void DrawComboBands(DrawingContext dc, double rowHeight, Func<double, double> x)
    {
        comboBandHits.Clear();
        foreach (var range in comboRanges)
        {
            var top = Header + range.FirstRow * rowHeight + 5;
            var bottom = Header + (range.LastRow + 1) * rowHeight - 5;
            if (!VisibleY(top, bottom) || !VisibleX(x(range.Start), x(range.End))) continue;
            var bounds = new Rect(x(range.Start), top, x(range.End) - x(range.Start), bottom - top);
            comboBandHits.Add((bounds, range.Mark));
            inputHitAreas.Add((bounds, range.Hint));
            // Register the band on the skill's existing decoration list. Selecting
            // either end updates both highlights without rerendering the diagram.
            MarkDecoration entry = new(new DrawingGroup(), bounds, Rect.Empty, comboBand, true, false);
            if (!decorations.TryGetValue(range.Mark, out var entries)) decorations[range.Mark] = entries = [];
            entries.Add(entry);
            PaintDecoration(entry, range.Mark == selected);
            dc.DrawDrawing(entry.Drawing);
        }
    }
}
