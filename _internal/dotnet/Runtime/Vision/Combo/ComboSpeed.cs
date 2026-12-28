namespace EndfieldLogs.Runtime.Vision;

internal static class ComboSpeed
{
    internal static double? Estimate(List<(double Time, double Progress)> samples, double now, double progress,
        double? lastMovement, bool fixedRail)
    {
        if (now - lastMovement > (fixedRail ? .5 : .2)) samples.Clear();
        if (samples.Count == 0 || now - samples[0].Time < .75) return null;
        if (fixedRail)
            return samples.Count >= 4 && now - lastMovement <= .35 ? Fixed(samples) : null;

        // Freehand rectangles and generic observations retain the original velocity evidence.
        var start = samples.FindIndex(p => now - p.Time <= .75);
        if (start < 0 || start == samples.Count - 1 || progress - samples[start].Progress <= .003) return null;
        var slopes = samples.Zip(samples.Skip(1)).Where(p => p.Second.Time > p.First.Time && p.Second.Progress > p.First.Progress)
            .Select(p => (p.Second.Progress - p.First.Progress) / (p.Second.Time - p.First.Time)).ToArray();
        if (slopes.Length == 0) return null;
        var speed = Median(slopes);
        var spread = Median(slopes.Select(s => Math.Abs(s - speed)).ToArray());
        return speed > .001 && spread < Math.Max(.002, speed * .3) ? speed : null;
    }

    private static double Median(double[] values)
    {
        Array.Sort(values);
        var middle = values.Length / 2;
        return values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle];
    }

    // Fit progress over elapsed time. Adjacent frames often show the same pixel column. Discarding
    // those frames would overestimate speed by a factor that depends on frame rate and resolution.
    private static double? Fixed(List<(double Time, double Progress)> points)
    {
        double t = 0, p = 0, tt = 0, tp = 0, pp = 0;
        var (time, progress) = points[0];
        foreach (var point in points)
        {
            var dt = point.Time - time;
            var dp = point.Progress - progress;
            t += dt; p += dp; tt += dt * dt; tp += dt * dp; pp += dp * dp;
        }
        var n = points.Count;
        var spread = tt - t * t / n;
        var covariance = tp - t * p / n;
        if (spread <= 0 || covariance <= 0) return null;
        var slope = covariance / spread;
        var variance = pp - p * p / n;
        // Reject flat, paused and discontinuous samples, even when the endpoints would imply a slope.
        return slope > .001 && p / n > .004 && variance > 0 && slope * covariance >= .90 * variance ? slope : null;
    }
}
