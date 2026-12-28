using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.Vision;

/// <summary>Observed cooldown state and bounded velocity evidence. An unreadable frame retains the last estimate.</summary>
public sealed class VisionSlotTracker
{
    private string state = "unknown";
    private double? progress, remaining, lastValid, lastMovement, estimateAt, estimateProgress, lowerAt;
    private double lowerAmount;
    private long? lastFrame;
    private readonly List<(double Time, double Progress)> samples = [];
    private bool held, fixedRail, confirmedReady;
    public void Invalid(double now) { samples.Clear(); lowerAt = null; held = lastValid is not null; }
    // A whole panel can disappear into the pause menu. Without evidence that the game is
    // still running, keep the last countdown rather than advancing it on the wall clock.
    internal void PanelMissing(double now)
    {
        Invalid(now);
        estimateAt = null;
    }

    public EvidenceObject Feed(VisionObservation observation, double now, long frameId)
    {
        if (frameId == lastFrame)
        { if (lastValid is null || now - lastValid > 1) Invalid(now); return Payload(now); }
        lastFrame = frameId;
        if (!observation.Readable || observation.Progress is null && !observation.Empty && !observation.Dead)
        { Invalid(now); return Payload(now); }
        // Grey / white near-full rails alternate during a switch. Require a stable drop before
        // allowing another cooldown cycle. A predicted ready state never blocks an actual reading.
        if ((fixedRail || observation.FixedRail) && confirmedReady && !observation.Ready && !observation.Empty && !observation.Dead &&
            observation.Progress is double lower)
        {
            var corroborated = lower < .8 && now - lowerAt is > 0 and <= .45 && Math.Abs(lower - lowerAmount) < .15;
            lowerAt = lower < .8 ? now : null; lowerAmount = lower;
            if (!corroborated)
            {
                lastValid = now; held = false;
                return Payload(now);
            }
        }
        lowerAt = null;
        lastValid = now; held = false;
        var desired = observation.Empty ? "empty" : observation.Dead ? "dead" : observation.Ready ? "ready" : "cooldown";
        confirmedReady = desired == "ready";
        if (desired != state) { samples.Clear(); fixedRail = false; }
        fixedRail |= observation.FixedRail;
        state = desired; var value = observation.Progress; var old = progress;
        if (value is not null && (old is null || Math.Abs(value.Value - old.Value) > .001)) lastMovement = now;
        var stationary = fixedRail && value == old && state == "cooldown";
        progress = value;
        if (!stationary) remaining = null;
        estimateAt = estimateProgress = null;
        if (state != "cooldown" || value is null) samples.Clear();
        else
        {
            if (old is not null && (value < old - .015 || value - old > .2)) samples.Clear();
            samples.Add((now, value.Value)); if (samples.Count > 128) samples.RemoveAt(0);
            while (samples.Count > 0 && now - samples[0].Time > 3) samples.RemoveAt(0);
            if (ComboSpeed.Estimate(samples, now, value.Value, lastMovement, fixedRail) is double speed)
            {
                remaining = Math.Max(0, (1 - value.Value) / speed * 1000);
                estimateAt = now; estimateProgress = value;
            }
        }
        return Payload(now);
    }

    public EvidenceObject Payload(double now)
    {
        var stale = lastValid is null || now - lastValid > 1; var value = progress; var estimate = remaining;
        if (held && state == "cooldown" && remaining is not null && estimateAt is not null)
        {
            var elapsed = Math.Max(0, now - estimateAt.Value) * 1000;
            if (elapsed >= remaining)
            { state = "ready"; progress = value = 1; remaining = estimate = 0; estimateAt = null; }
            else { value = estimateProgress + (1 - estimateProgress) * elapsed / remaining; estimate -= elapsed; }
        }
        if (state == "ready") { value = 1; estimate = 0; }
        return TraceData.Make(("status", state), ("progress", value), ("estimated_remaining_ms", estimate), ("stale", stale), ("held", held));
    }
}
