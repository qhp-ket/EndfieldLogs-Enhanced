using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleTimeline
{
    private double? referenceTime;
    private Rect energyArea;
    private double? energyMaximum;
    internal EnergySeries Energy { get; }
    internal IReadOnlyList<ControlSegment> Control { get; }
    internal Rect EnergyArea => energyArea;
    private const int EnergyTrackRows = 5;
    internal int EnergyRows => (Control.Count > 0 ? 1 : 0) + (Energy.Samples.Count > 0 || energyChanges.Length > 0 ? EnergyTrackRows : 0);
    internal int ObservationRows => EnergyRows + Enemies.Tracks.Sum(track => track.Samples.Count > 0 ? 3 : 1);
    internal event Action<double?>? ReferenceChanged;
    internal void SetReference(double? stamp) { if (referenceTime == stamp) return; referenceTime = stamp; UpdateReference(); }
    private void UpdateReference()
    {
        var x = referenceTime is { } time ? Labels + time / Duration * Math.Max(1, ActualWidth - Labels - 10) : (double?)null;
        if (x < viewportX + Labels || viewportWidth > 0 && x > viewportX + viewportWidth) x = null;
        reference.Set(x, StickyHeaderTop + Header, ActualHeight, referenceTime is { } stamp ? BattleDetails.Time(stamp, frames) : null,
            14 * fontScale, Ink, CanvasBackground, viewportX + Labels, viewportWidth > 0 ? viewportX + viewportWidth : ActualWidth,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
    internal static IEnumerable<int> EnergyTicks(double maximum)
    {
        // Bound tick count even for malformed imported logs.
        for (int value = 0; value <= Math.Min(10000, maximum); value += 100) yield return value;
    }

    private void AxisLabel(DrawingContext dc, string value, double y)
    {
        var label = new FormattedText(value, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, typeface, 11 * fontScale, Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        Text(dc, value, new(Labels - 8 - label.Width, y - label.Height / 2), Ink, 11);
    }

    private void DrawObservations(DrawingContext dc, double top, double rowHeight, Func<double, double> x)
    {
        energyArea = Rect.Empty; var ink = Ink;
        if (Control.Count > 0)
        {
            if (VisibleY(top, top + rowHeight))
            {
            Text(dc, "主控观测", new(12, top + 7), ink);
            var range = VisibleSamples(Control, static segment => segment.Start, neighbors: true);
            for (var index = range.First; index < range.End; index++)
            {
                var segment = Control[index];
                var left = x(Math.Clamp(segment.Start, 0, Duration)); var right = x(Math.Clamp(segment.End, 0, Duration)); if (right <= left) continue;
                var rect = new Rect(left, top + 4, right - left, rowHeight - 8);
                var ownerIndex = ownerOrder.GetValueOrDefault(segment.Character, -1);
                dc.DrawRectangle(ownerIndex < 0 ? Brushes.LightGray : controlColors[ownerIndex % controlColors.Length], null, rect);
                if (rect.Width > 30) Text(dc, names.GetValueOrDefault(segment.Character, segment.Name), new(rect.X + 4, rect.Y + 3), Brushes.Black, width: rect.Width - 8);
                inputHitAreas.Add((rect, $"主控：{names.GetValueOrDefault(segment.Character, segment.Name)}\n{segment.Start / 1000:N3}–{segment.End / 1000:N3} 秒"));
            }
            }
            top += rowHeight;
        }
        if (Energy.Samples.Count == 0 && energyChanges.Length == 0) return;
        var height = rowHeight * EnergyTrackRows; energyArea = new(Labels, top, Math.Max(1, ActualWidth - Labels - 10), height);
        if (!VisibleY(top, top + height)) return;
        Text(dc, "全队共享技力", new(12, top + 6), ink); Text(dc, Energy.Capacity is null ? "上限未知" : $"上限 {Energy.Capacity:N0}", new(12, top + 26 * fontScale), ink, 11);
        if (height >= 62 * fontScale) Text(dc, "100 点 = 1 格", new(12, top + 45 * fontScale), ink, 10);
        var maximum = energyMaximum ??= Energy.Samples.Select(row => EvidenceView.Number(row.Get("value")) ?? 0)
            .Concat(Energy.Segments.SelectMany(row => new[] { row.StartValue, row.EndValue }))
            .Concat(energyChanges.SelectMany(row => new[] { row.Before ?? 0, row.After ?? 0 })).Append(Energy.Capacity ?? 1).Max();
        double Y(double value) => top + height - 12 - value / maximum * Math.Max(1, height - 12 - 22 * fontScale);
        var grid = axisGridPen;
        foreach (var value in EnergyTicks(maximum))
        {
            dc.DrawLine(grid, new(Labels, Y(value)), new(ActualWidth - 10, Y(value)));
            AxisLabel(dc, $"{value:N0}", Y(value));
        }
        dc.PushClip(new RectangleGeometry(energyArea));
        var estimated = palette.EnergyCurve;
        var segments = VisibleSamples(Energy.Segments, static segment => segment.Start, neighbors: true);
        for (var index = segments.First; index < segments.End; index++)
        { var segment = Energy.Segments[index]; dc.DrawLine(estimated, new(x(segment.Start), Y(segment.StartValue)), new(x(segment.End), Y(segment.EndValue))); }
        DrawEnergyChanges(dc, x, Y);
        var samples = VisibleSamples(Energy.Samples, static sample => EvidenceView.Number(sample.Get("time_ms"))!.Value);
        for (var index = samples.First; index < samples.End; index++)
        {
            var sample = Energy.Samples[index];
            var time = EvidenceView.Number(sample.Get("time_ms"))!.Value; var value = EvidenceView.Number(sample.Get("value"))!.Value;
            dc.DrawEllipse(estimated.Brush, null, new(x(time), Y(value)), 2, 2);
        }
        dc.Pop();
        DrawEnergyLegend(dc, top);
    }
    internal string ObservationTooltip(Point point)
    {
        if (!energyArea.Contains(point)) return PoiseTooltip(point);
        var stamp = Math.Clamp((point.X - Labels) / Math.Max(1, ActualWidth - Labels - 10), 0, 1) * Duration;
        var result = EnergyObservations.At(Energy, stamp);
        if (IsTheory && result.Value != null) result.Evidence = "Endaxis 模拟";
        if (EnergyChangeTooltip(stamp) is { Length: > 0 } changes)
            return result.Value is { } points ? $"{changes}\n共享技力 {points:0.##} 点 · {result.Evidence}" : changes;
        return $"全队共享技力 · {stamp / 1000:N3} 秒\n{(result.Value is { } value ? value.ToString("N3") : "未知")} · {result.Evidence}\n" + string.Join("\n", Energy.Notes);
    }
}
