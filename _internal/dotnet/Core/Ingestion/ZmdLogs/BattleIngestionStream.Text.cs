namespace EndfieldLogs.Core.Ingestion;

public sealed partial class BattleIngestionStream
{
    /// <returns>Whether the row had a trace timestamp and entered the stream.</returns>
    public bool Accept(int lineNumber, string line)
    {
        EvidenceCount = Math.Max(EvidenceCount, lineNumber);
        if (ResourceSignals != null) ObserveResourceClock(lineNumber, line);
        Ink.Observe(lineNumber, line);
        HasIdentityInference |= line.Contains(" IDENTITY_INFERENCE ", StringComparison.Ordinal);
        // Session reset applies even to a row with no usable timestamp.
        if (line.Contains("GAME_TIMER_RESET source=CAPTURE_SESSION_START", StringComparison.Ordinal))
            Entities.CriticalAttributesByActor.Clear();
        if (TraceFields.PrefixedTimestampMs(line) is not long stamp)
        {
            OfficialTimerCollector.Observe(lineNumber, line, null);
            return false;
        }
        TimestampClockOrigin ??= stamp;
        const long day = 86_400_000;
        var difference = (stamp-TimestampClockOrigin.Value) % day;
        var time = TimestampClockOrigin.Value+(difference < 0 ? difference+day : difference);
        if (line.Contains("TIMER_", StringComparison.Ordinal) || line.Contains("GAME_INST_", StringComparison.Ordinal)
            || line.Contains("GAME_MECHANICS_TIME_FREEZE", StringComparison.Ordinal)) TimerObservedTimes[lineNumber] = time;
        FirstContextMs ??= time;
        LastContextMs = time;
        OfficialTimerCollector.Observe(lineNumber, line, time);
        PartyActorIds.UnionWith(ActorIdentity.PartyActorIds(line));
        if (line.Contains(" SQUAD ", StringComparison.Ordinal))
            ActorIdentity.ObserveSquad(line, PartyActorIds, Loadouts.SquadActorKeys);

        if (Entities.Observe(line, lineNumber, time)) return true;
        if (buffPackets.Observe(line, lineNumber, time)) return true;
        if (Loadouts.ObserveGroup(line, lineNumber, time)) return true;
        if (Timers.ObserveStage(line)) return true;
        if (Loadouts.ObserveSnapshot(line, lineNumber, time)) return true;
        if (Timers.ObserveTimer(line, time)) return true;
        if (Skills.Observe(line, lineNumber, time)) return true;
        if (Loadouts.ObserveCharacterSkills(line, lineNumber, time)) return true;
        if (dynamics.Observe(line, lineNumber, time)) return true;
        if (Buffs.ObserveBlackboard(line)) return true;
        if (Packets.Observe(line, lineNumber, time)) return true;
        lifecycle.Observe(line, lineNumber, time);
        return true;
    }

    public void Accept(IEnumerable<(int LineNumber, string Text)> batch)
    {
        foreach (var (line, text) in batch) Accept(line, text);
    }

    private long textTick = -1;
    private int textSession = 1;

    // GAME_CLOCK_TICK precedes the operations of a game tick. BUFF rows in
    // the text format omit the tick, while HP_V2 also has its own clock.
    private void ObserveResourceClock(int lineNumber, string line)
    {
        if (line.Contains("GAME_TIMER_RESET source=CAPTURE_SESSION_START", StringComparison.Ordinal))
        {
            textSession++;
            textTick = -1;
        }
        if (line.Contains(" GAME_CLOCK_TICK source=CS_BATTLE_OP ", StringComparison.Ordinal) ||
            line.Contains(" GAME_TIMER_TICK ", StringComparison.Ordinal))
        {
            if (long.TryParse(TraceFields.Token(line, "tickMs"), out var tick) && tick >= 0)
            {
                if (tick < textTick) textSession++;
                textTick = tick;
            }
            return;
        }
        if (textTick < 0) return;
        if (line.Contains(" HP_V2 ", StringComparison.Ordinal))
        {
            var time = long.TryParse(TraceFields.Token(line, "clientTick"), out var hit) && hit >= 0 ? hit : textTick;
            var op = long.TryParse(TraceFields.Token(line, "packetSeq"), out var sequence) ? sequence : -1;
            ResourceSignals!.ObserveText(new(lineNumber, textSession, op, time));
        }
        else if (line.Contains(" BUFF_START ", StringComparison.Ordinal) || line.Contains(" BUFF_END ", StringComparison.Ordinal))
            ResourceSignals!.ObserveText(new(lineNumber, textSession, -1, textTick));
    }
}
