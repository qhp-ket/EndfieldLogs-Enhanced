using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed record EnergyChange(double Time, double Line, string Actor, string Kind, double Delta, string Skill)
{
    internal double? Before { get; set; }
    internal double? After => Before + Delta;
}

// Display projection only. Keep measured balances and assigned amounts independent of interpolation.
internal static class EnergyCurve
{
    internal static (EnergySeries Series, EnergyChange[] Changes) Build(EvidenceObject snapshot, EvidenceObject? rules)
    {
        var series = EnergyObservations.Build(snapshot, rules);
        var changes = EvidenceView.Rows(snapshot.Get("energy_events")).Select(row =>
        {
            var kind = EvidenceView.Text(row.Get("kind"));
            var amount = EvidenceView.Number(row.Get("amount")) ?? 0;
            return new EnergyChange(EvidenceView.Number(row.Get("ts_ms_from_start")) ?? -1,
                EvidenceView.Number(row.Get("line_no")) ?? 0, EvidenceView.Text(row.Get("character_key")),
                kind, kind == "spent" ? -amount : amount, EvidenceView.Text(row.Get("skill_key")));
        }).Where(c => c.Time >= 0 && double.IsFinite(c.Delta) && c.Delta != 0)
            .OrderBy(c => c.Time).ThenBy(c => c.Line).ToArray();
        if (changes.Length == 0 || series.Samples.Count == 0) return (series, changes);

        var events = changes.ToLookup(c => c.Time);
        var samples = series.Samples.ToLookup(row => EvidenceView.Number(row.Get("time_ms"))!.Value);
        var times = new SortedSet<double>(events.Select(group => group.Key));
        times.UnionWith(samples.Select(group => group.Key));
        foreach (var segment in series.Segments) { times.Add(segment.Start); times.Add(segment.End); }

        List<EnergySegment> curve = [];
        double? balance = null;
        var index = 0;
        var previous = times.Min;
        foreach (var time in times)
        {
            while (index < series.Segments.Count && series.Segments[index].End <= previous) index++;
            var span = index < series.Segments.Count ? series.Segments[index] : null;
            if (span != null && (span.Start > previous || time == previous)) span = null;
            // Retain recovery pauses and unknown gaps. Apply a cast only once, even when
            // the original estimate already deducted it at the segment boundary.
            var start = balance ?? span?.StartValue;
            double? before = span != null && start is { } initial
                ? Math.Clamp(initial + span.Rate * (time - previous) / 1000, 0, span.Capacity) : null;

            var readings = samples[time];
            var measured = readings.LastOrDefault() is { } sample ? EvidenceView.Number(sample.Get("value")) : null;
            balance = measured ?? before;
            if (events.Contains(time))
            {
                var steps = events[time].ToArray();
                PlaceSteps(steps, readings, before);
                before = steps[0].Before ?? before;
                balance = steps[^1].After ?? measured;
            }
            if (span != null && start is { } left && before is { } right)
            {
                var rate = (right - left) * 1000 / (time - previous);
                curve.Add(new(previous, time, left, right, rate, span.Capacity));
            }
            previous = time;
        }
        return (series with { Segments = curve }, changes);
    }

    private static void PlaceSteps(EnergyChange[] steps, IEnumerable<EvidenceObject> readings, double? estimate)
    {
        // AddValue carries the balance AFTER that log line. Work backwards from each
        // measurement so simultaneous effects retain their individual amounts and order.
        Dictionary<double, double> byLine = [];
        foreach (var reading in readings)
            byLine[EvidenceView.Number(reading.Get("line_no")) ?? 0] = EvidenceView.Number(reading.Get("value"))!.Value;
        double? next = byLine.TryGetValue(0, out var last) ? last : null;
        for (var i = steps.Length - 1; i >= 0; i--)
        {
            var step = steps[i];
            if (step.Line > 0 && byLine.TryGetValue(step.Line, out var value)) next = value;
            next -= step.Delta;
            if (next >= 0) step.Before = next;
        }

        // No measurement for an estimated cast. Keep the full cost even if the preceding
        // estimate was too low. With no anchor at all, leave the balance unknown.
        foreach (var step in steps)
        {
            if (step.Before == null && estimate is { } value)
                step.Before = Math.Max(-step.Delta, value);
            estimate = step.After;
        }
    }
}
