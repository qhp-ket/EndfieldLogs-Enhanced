using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.Capture;

// The pause clock is also used for cast recency. BUFFs have their own game-time samples.
internal sealed class HudClock
{
    private long? frozenAt;
    private long lastTransition, excluded;
    private long? buffOrigin;
    private long latestTick;
    internal bool Paused => frozenAt.HasValue;
    internal long Time(long packetTime) => Math.Min(frozenAt ?? packetTime, packetTime) - excluded;

    internal static string TickField(string type) => type switch
    {
        "GAME_CLOCK_TICK" => "tick_ms",
        "CS_PING" => "logical_ts",
        _ => "client_tick_tms",
    };

    // The first logical sample joins the existing pause-adjusted time line. Game ticks already
    // account for pauses and slow motion. Never run a timer ahead of them between packets.
    internal long ObserveTick(long packetTime, long tick)
    {
        buffOrigin ??= Time(packetTime) - tick;
        latestTick = Math.Max(latestTick, tick);
        // A buffered start can precede the latest operation or heartbeat. Preserve its own tick.
        return buffOrigin.Value + tick;
    }

    internal long BuffTime(long now) => buffOrigin is long origin ? origin + latestTick : Time(now);

    internal BuffChange Stamp(BuffChange change) => change with
    {
        Timestamp = change.ClientTick is long tick ? ObserveTick(change.Timestamp, tick) : BuffTime(change.Timestamp)
    };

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
        buffOrigin = null;
        latestTick = 0;
        lastTransition = excluded = 0;
    }
}
