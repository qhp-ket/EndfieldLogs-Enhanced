namespace EndfieldLogs.Runtime.Capture;

// Packet timestamps and the UI clock are Unix milliseconds. Only HUD lifetimes use this time line.
internal sealed class HudClock
{
    private long? frozenAt;
    private long lastTransition, excluded;
    internal bool Paused => frozenAt.HasValue;
    internal long Time(long packetTime) => Math.Min(frozenAt ?? packetTime, packetTime) - excluded;

    internal void SetPaused(bool paused, long time)
    {
        if (time < lastTransition) return;
        lastTransition = time;
        if (paused) frozenAt ??= time;
        else if (frozenAt is long start)
        {
            excluded += time - start;
            frozenAt = null;
        }
    }

    internal void Reset()
    {
        frozenAt = null;
        lastTransition = excluded = 0;
    }
}
