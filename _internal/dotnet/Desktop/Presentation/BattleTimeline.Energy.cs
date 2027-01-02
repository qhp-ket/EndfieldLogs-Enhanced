using System.Windows;
using EndfieldLogs.Runtime.History;
using System.Windows.Media;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleTimeline
{
    private readonly EnergyChange[] energyChanges;
    private readonly bool hasHeavyExecution;
    private readonly Dictionary<Brush, Pen> energyPens = [];

    private void DrawEnergyChanges(DrawingContext dc, Func<double, double> x, Func<double, double> y)
    {
        var range = VisibleSamples(energyChanges, static change => change.Time);
        for (var index = range.First; index < range.End; index++)
        {
            var change = energyChanges[index];
            var brush = change.Kind == "heavy_execution" ? EnergyDisplay.HeavyExecution
                : palette.Character(ownerOrder.GetValueOrDefault(change.Actor, -1));
            if (!energyPens.TryGetValue(brush, out var pen))
                energyPens[brush] = pen = Frozen(new Pen(brush, 3.2));
            var left = x(change.Time);
            if (change.Before is { } before && change.After is { } after)
            {
                if (before == after) dc.DrawEllipse(brush, null, new(left, y(after)), 2.5, 2.5);
                else dc.DrawLine(pen, new(left, y(before)), new(left, y(after)));
            }
            else
                dc.DrawEllipse(null, pen, new(left, energyArea.Bottom - 5), 2, 2);
        }
    }

    private void DrawEnergyLegend(DrawingContext dc, double top)
    {
        var left = viewportX + Labels + 6;
        if (Energy.Samples.Count > 0)
        {
            Text(dc, IsTheory ? "● 模拟技力" : "● 实测  ┄ 推算", new(left, top + 2), Ink, 10);
            left += 92 * fontScale;
        }
        if (hasHeavyExecution)
        {
            dc.DrawRectangle(EnergyDisplay.HeavyExecution, null, new Rect(left, top + 5 * fontScale, 4, 9 * fontScale));
            Text(dc, "重击／处决", new(left + 8, top + 2), Ink, 10);
        }
    }

    private string EnergyChangeTooltip(double stamp)
    {
        var tolerance = 5 * Duration / energyArea.Width;
        var low = 0; var high = energyChanges.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (energyChanges[middle].Time < stamp - tolerance) low = middle + 1;
            else high = middle;
        }
        var matches = energyChanges.Skip(low).TakeWhile(change => change.Time <= stamp + tolerance)
            .OrderBy(change => Math.Abs(change.Time - stamp))
            .Select(change => $"{BattleDetails.Time(change.Time, frames)}  {names.GetValueOrDefault(change.Actor, "")}  "
                + $"{EnergyDisplay.Label(change.Kind)} {Math.Abs(change.Delta) / 100:0.##} 格"
                + (IsTheory ? "（模拟）" : change.Kind == "spent" ? "（技能表）" : "")
                + (change.Before == null ? "（余额未知）" : $" · {change.Before:0.##} → {change.After:0.##} 点")
                + (change.Capped ? "（推算已达上限）" : "") + (change.Skill.Contains('_') ? "" : $"  {change.Skill}"));
        return string.Join("\n", matches);
    }
}
