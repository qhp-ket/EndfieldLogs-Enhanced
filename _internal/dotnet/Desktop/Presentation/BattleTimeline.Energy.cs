using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleTimeline
{
    private sealed record EnergyChange(double Time, string Actor, string Kind, double Bars, string Skill);
    private readonly EnergyChange[] energyChanges;
    private readonly Dictionary<string, Pen> energyPens = [];
    private static EnergyChange[] ReadEnergyChanges(EvidenceObject snapshot) =>
        EvidenceView.Rows(snapshot.Get("energy_events")).Select(row => new EnergyChange(
            EvidenceView.Number(row.Get("ts_ms_from_start")) ?? -1, EvidenceView.Text(row.Get("character_key")),
            EvidenceView.Text(row.Get("kind")), (EvidenceView.Number(row.Get("amount")) ?? 0) / 100,
            EvidenceView.Text(row.Get("skill_key")))).Where(change => change.Time >= 0 && change.Bars > 0).ToArray();

    private void DrawEnergyChanges(DrawingContext dc, Func<double, double> x)
    {
        var range = VisibleSamples(energyChanges, static change => change.Time);
        for (var index = range.First; index < range.End;)
        {
            var time = energyChanges[index].Time;
            var end = index + 1;
            while (end < range.End && energyChanges[end].Time == time) end++;
            // Stack simultaneous changes vertically, preserving the exact time coordinate.
            var left = x(time); var top = energyArea.Top + 18 * fontScale;
            var height = (energyArea.Bottom - top) / (end - index);
            var cap = Math.Min(8, height * .35);
            for (; index < end; index++, top += height)
            {
                var change = energyChanges[index];
                if (!energyPens.TryGetValue(change.Actor, out var pen))
                    energyPens[change.Actor] = pen = Frozen(new Pen(EnergyDisplay.Character(ownerOrder.GetValueOrDefault(change.Actor, -1)), 2.6));
                dc.DrawLine(pen, new(left, top), new(left, top + height - cap - 2));
                dc.DrawRectangle(EnergyDisplay.Kind(change.Kind), null, new Rect(left - 2.5, top + height - cap - 1, 5, cap));
            }
        }
    }

    private void DrawEnergyLegend(DrawingContext dc, double top)
    {
        var left = viewportX + Labels + 6;
        if (Energy.Samples.Count > 0)
        {
            Text(dc, "● 实测  ┄ 推算", new(left, top + 2), Ink, 10);
            left += 92 * fontScale;
        }
        if (energyChanges.Length == 0) return;
        foreach (var kind in new[] { "spent", "refunded", "recovered", "heavy_execution" })
        {
            dc.DrawRectangle(EnergyDisplay.Kind(kind), null, new Rect(left, top + 5, 5, 8));
            Text(dc, EnergyDisplay.Label(kind), new(left + 8, top + 2), Ink, 10);
            left += 46 * fontScale;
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
            .Select(change => $"{BattleDetails.Time(change.Time, frames)}  {names.GetValueOrDefault(change.Actor, change.Actor)}  "
                + $"{EnergyDisplay.Label(change.Kind)} {change.Bars:0.##} 格"
                + (change.Kind == "spent" ? "（技能表）" : "") + $"  {change.Skill}");
        return string.Join("\n", matches);
    }
}
