using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Runtime.History.EnergyObservations;

namespace EndfieldLogs.Runtime.History;

public sealed record EnergyChange(double Time, double Line, string Actor, string Kind, double Delta, string Skill)
{
    public double? Before { get; internal set; }
    public double? After { get; internal set; }
    public bool Capped { get; internal set; }
}

// Display projection only. Keep measured balances and assigned amounts independent of interpolation.
public static class EnergyCurve
{
    public static (EnergySeries Series, EnergyChange[] Changes) Build(EvidenceObject snapshot, EvidenceObject? rules)
    {
        var changes = Changes(snapshot);
        var series = Calculate(snapshot, rules, changes);
        if (series.Segments.Count == 0 || snapshot.Get("axis_sp") is EvidenceArray) return (series, changes);
        List<EnergySegment> curve = [];
        foreach (var span in series.Segments) Append(curve, span);
        return (series with { Segments = curve }, changes);
    }

    internal static EnergyChange[] Changes(EvidenceObject snapshot) =>
        Rows(snapshot.Get("energy_events")).Select(row =>
        {
            var kind = Text(row.Get("kind"));
            var amount = Number(row.Get("amount")) ?? 0;
            return new EnergyChange(Number(row.Get("ts_ms_from_start")) ?? -1,
                Number(row.Get("line_no")) ?? 0, Text(row.Get("character_key")),
                kind, kind == "spent" ? -amount : amount, Text(row.Get("skill_key")));
        }).Where(c => c.Time >= 0 && double.IsFinite(c.Delta) && c.Delta != 0)
            .OrderBy(c => c.Time).ThenBy(c => c.Line).ToArray();

    // One ordered pass for measured anchors, inferred costs, pauses and attributed steps.
    internal static List<EnergySegment> Integrate(EvidenceObject[] samples, EnergyChange[] changes,
        Dictionary<double, double> costs, List<(double Start, double End)> pauses,
        double end, double capacity, double? recovery, HashSet<string> missing)
    {
        var readings = samples.ToLookup(row => Number(row.Get("time_ms"))!.Value);
        var events = changes.ToLookup(c => c.Time);
        var first = Number(samples[0].Get("time_ms"))!.Value;
        SortedSet<double> times = [first, end];
        times.UnionWith(readings.Select(group => group.Key));
        times.UnionWith(events.Select(group => group.Key));
        times.UnionWith(costs.Keys);
        Dictionary<double, int> pauseChanges = [];
        foreach (var (start, stop) in pauses)
        {
            times.Add(start);
            times.Add(stop);
            pauseChanges[start] = pauseChanges.GetValueOrDefault(start) + 1;
            pauseChanges[stop] = pauseChanges.GetValueOrDefault(stop) - 1;
        }
        List<EnergySegment> segments = [];
        var paused = 0;
        double? balance = null;
        var previous = first;
        foreach (var time in times)
        {
            if (time > end) break;
            var rate = paused > 0 ? 0 : recovery;
            paused += pauseChanges.GetValueOrDefault(time);
            if (time < first) continue;
            var start = balance;
            if (time > previous && recovery is null)
                missing.Add("恢复速度未知的区间不补画；不套用普通关卡 8/s");
            double? before = time > previous && start.HasValue && recovery.HasValue
                ? Math.Clamp(start.Value + rate!.Value * (time - previous) / 1000, 0, capacity) : null;
            var points = readings[time];
            var last = points.LastOrDefault();
            var measured = last == null ? null : Number(last.Get("value"));
            balance = measured ?? before;
            if (events.Contains(time))
            {
                var steps = events[time].ToArray();
                PlaceSteps(steps, points, before, capacity);
                before = steps[0].Before ?? before;
                var lastLine = last == null ? 0 : Number(last.Get("line_no")) ?? 0;
                // A subsequent SyncCurValue corrects the estimate, without changing the assigned cost.
                if (measured == null || (lastLine > 0 && lastLine < steps[^1].Line))
                    balance = steps[^1].After;
            }
            if (last == null && balance.HasValue && costs.TryGetValue(time, out var cost))
                balance = Math.Max(0, balance.Value - cost);
            if (time > previous && start.HasValue && before.HasValue && recovery.HasValue)
                segments.Add(new(previous, time, start.Value, before.Value, rate!.Value, capacity));
            foreach (var point in points) recovery = Number(point.Get("recovery_speed")) ?? recovery;
            previous = time;
        }
        return segments;
    }

    // Recovery stops at the cap, even on records without individual skill events.
    private static void Append(List<EnergySegment> curve, EnergySegment span)
    {
        var delta = span.EndValue - span.StartValue;
        if (span.Rate > 0 && span.EndValue == span.Capacity && delta > 0)
        {
            var cappedAt = span.Start + delta * 1000 / span.Rate;
            if (cappedAt > span.Start && cappedAt < span.End)
            {
                curve.Add(span with { End = cappedAt });
                curve.Add(span with { Start = cappedAt, StartValue = span.EndValue, Rate = 0 });
                return;
            }
        }
        curve.Add(span with { Rate = delta * 1000 / (span.End - span.Start) });
    }

    internal static void PlaceSteps(EnergyChange[] steps, IEnumerable<EvidenceObject> readings, double? estimate, double? capacity)
    {
        // AddValue carries the balance AFTER that log line. Work backwards from each
        // measurement so simultaneous effects retain their individual amounts and order.
        Dictionary<double, double> byLine = [];
        foreach (var reading in readings)
            byLine[Number(reading.Get("line_no")) ?? 0] = Number(reading.Get("value"))!.Value;
        double? next = byLine.TryGetValue(0, out var last) ? last : null;
        for (var i = steps.Length - 1; i >= 0; i--)
        {
            var step = steps[i];
            if (step.Line > 0 && byLine.TryGetValue(step.Line, out var value)) next = value;
            next -= step.Delta;
            if (next >= 0) { step.Before = next; step.After = next + step.Delta; }
        }

        // No measurement for an estimated cast. Keep the full cost even if the preceding
        // estimate was too low. With no anchor at all, leave the balance unknown.
        var ordered = byLine.Where(p => p.Key > 0).OrderBy(p => p.Key).ToArray();
        var cursor = 0;
        foreach (var step in steps)
        {
            while (cursor < ordered.Length && ordered[cursor].Key < step.Line)
                estimate = ordered[cursor++].Value;
            if (step.Before == null && estimate is { } value)
            {
                step.Before = Math.Max(-step.Delta, value);
                step.After = step.Before + step.Delta;
                // Only cap an inferred gain. The event amount and measured balances stay intact.
                if (step.Delta > 0 && step.After > capacity)
                {
                    step.After = capacity;
                    step.Capped = true;
                }
            }
            estimate = step.After;
        }
    }
}
