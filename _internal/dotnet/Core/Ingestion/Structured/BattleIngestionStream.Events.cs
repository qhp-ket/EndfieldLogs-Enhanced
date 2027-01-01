using EndfieldLogs.Core.Events;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;

namespace EndfieldLogs.Core.Ingestion;

public sealed partial class BattleIngestionStream
{
    /// <summary>Structured families are connected incrementally; unknown families never silently disappear.</summary>
    public void Accept(int evidenceIndex, BattleEvent item)
    {
        if (item.Type == "damage") StructuredDamage.Accept(item, evidenceIndex, lifecycle, Packets);
        else if (item.Type is "damage_raw" or "damage_baseline" or "legacy_attribute_modifier" or "legacy_damage_modifier")
            HistoricalEvidenceWire.Accept(item, Packets, Buffs);
        else if (item.Type is "entity_stats" or "entity_attributes" or "entity_value" or "entity_die" or "ability_spawn")
            StructuredEntity.Accept(StructuredEntity.Observation(item), evidenceIndex, item.CapturedAtMs, Entities, PartyActorIds);
        else if (item.Type is "squad" or "actor_mapping") StructuredIdentity.Accept(item, PartyActorIds, Loadouts.SquadActorKeys);
        else if (item.Type == "identity_inference")
        {
            StructuredIdentity.Accept(item, PartyActorIds, Loadouts.SquadActorKeys);
            HasIdentityInference = true;
            Buffs.PendingRecord = null;
        }
        else if (item.Type == "character_skills") StructuredCharacterSkills.Accept(item, evidenceIndex, Loadouts);
        else if (item.Type is "loadout_group" or "loadout_slot" or "loadout_stats") StructuredLoadout.Accept(item, evidenceIndex, Loadouts);
        else if (item.Type is "skill_cast" or "atb" or "poise") StructuredSkill.Accept(item, evidenceIndex, Skills, Packets);
        else if (item.Type == "buff_apply") BuffApplication.Accept(item, evidenceIndex, Buffs, buffPackets, Loadouts.SquadActorKeys);
        else if (item.Type == "buff_reduce") BuffApplication.Reduce(item, Buffs);
        else if (item.Type is "buff_start" or "buff_end" or "buff_blackboard") StructuredBuff.Accept(item, evidenceIndex, Buffs);
        else if (item.Type is "buff_creation" or "buff_origin" or "buff_enable" or "buff_keyword" or "buff_unresolved") StructuredBuffPacket.Accept(item, evidenceIndex, buffPackets);
        else if (item.Type is "blackboard_dynamic" or "buff_attribute_refresh" or "blackboard_skill_setting") StructuredDynamic.Accept(item, evidenceIndex, dynamics);
        else if (item.Type is "blackboard_calculation" or "blackboard_modify" or "blackboard_preset" or "ink_release") BlackboardWire.Observation(item);
        else if (item.Type is "clock_tick" or "clock_sync" or "time_freeze_request" or "time_freeze_state")
        {
            var clock = ClockWire.Observation(item);
            if (clock.Source == "GAME_TIMER_TICK") TimerObservedTimes[evidenceIndex] = item.CapturedAtMs;
            if (clock.Source is "GAME_TIMER_TICK" or "HEARTBEAT") Buffs.PendingRecord = null;
        }
        else if (item.Type is "battle_timer" or "official_timer" or "battle_phase" or "battle_timer_missing")
        {
            var (marker, fields) = TimerWire.Observation(item);
            if (marker == "GAME_TIMER_RESET" && fields.GetValueOrDefault("source") == "CAPTURE_SESSION_START") Entities.CriticalAttributesByActor.Clear();
            Timers.ObserveTimer(marker, fields, item.CapturedAtMs);
            if (item.Type != "battle_phase") TimerObservedTimes[evidenceIndex] = item.CapturedAtMs;
        }
        else if (item.Type is "game_instance" or "game_mechanics" or "scene_battle" or "battle_reset" or "session_warning")
        {
            var data = ContextWire.Observation(item);
            if (item.Type == "game_instance" || item.Type == "game_mechanics" && data.Get("action") is EvidenceText { Value: "time_freeze" })
                TimerObservedTimes[evidenceIndex] = item.CapturedAtMs;
        }
        else if (item.Type is "dungeon" or "contracts" or "battle_result")
        {
            var (marker, fields, tags) = StageWire.Observation(item);
            Timers.ObserveStage(marker, fields, tags);
        }
        else throw new NotSupportedException("Structured ingestion is not connected for " + item.Type);
        OfficialTimerCollector.Observe(evidenceIndex, item);
        ResourceSignals?.Observe(evidenceIndex, item, Buffs.PendingRecord?.EventKey);
        Ink.Observe(evidenceIndex, item);
        EvidenceCount = Math.Max(EvidenceCount, evidenceIndex);
        TimestampClockOrigin ??= item.CapturedAtMs;
        FirstContextMs ??= item.CapturedAtMs;
        LastContextMs = item.CapturedAtMs;
    }

    public void Accept(IEnumerable<(int EvidenceIndex, TraceEvent Event)> batch)
    {
        foreach (var (index, item) in batch) Accept(index, item);
    }
}
