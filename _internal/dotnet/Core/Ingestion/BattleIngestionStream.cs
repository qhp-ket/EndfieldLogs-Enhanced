using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Timing;
using EndfieldLogs.Core.Allocation;

namespace EndfieldLogs.Core.Ingestion;

/// <summary>Single-owner trace ingestion. Dispatch order is part of the evidence contract.</summary>
public sealed partial class BattleIngestionStream
{
    public EntityObservationState Entities { get; } = new();
    public PacketObservationState Packets { get; } = new();
    public PartyObservationState Party { get; } = new();
    public SkillObservationState Skills { get; } = new();
    public TimerObservationState Timers { get; }
    public LoadoutObservations Loadouts { get; }
    public HitObservationState Hits { get; }
    public BuffInstanceState Buffs { get; }
    private readonly BuffPacketObservations buffPackets;
    private readonly BuffDynamicObservations dynamics;
    private readonly HitBuffLifecycleObservations lifecycle;
    public long? TimestampClockOrigin { get; private set; }
    public long? FirstContextMs { get; private set; }
    public long? LastContextMs { get; private set; }
    public HashSet<string> PartyActorIds { get; } = new(StringComparer.Ordinal);
    public Dictionary<int, long> TimerObservedTimes { get; } = [];
    public TimerEvidenceCollector OfficialTimerCollector { get; } = new();
    public int EvidenceCount { get; private set; }
    internal Resources.ResourceSignals? ResourceSignals { get; }
    public InkObservationLog Ink { get; } = new();
    public bool HasIdentityInference { get; private set; }

    public BattleIngestionStream(BattleIngestionResources resources,
        IReadOnlyDictionary<string, EvidenceObject>? loadoutOverrides = null,
        IReadOnlyDictionary<string, CriticalAttributeObservation>? criticalOverrides = null)
    {
        foreach (var (key, row) in criticalOverrides ?? new Dictionary<string, CriticalAttributeObservation>())
        {
            CriticalAttributeObservation copy = new(row.Template);
            foreach (var pair in row.Values) copy.Values[pair.Key] = pair.Value;
            foreach (var pair in row.Lines) copy.Lines[pair.Key] = pair.Value;
            foreach (var pair in row.Times) copy.Times[pair.Key] = pair.Value;
            Entities.CriticalAttributesByActor[key] = copy;
        }
        Timers = new(resources.Dungeon);
        Loadouts = new(resources.Loadouts, resources.Identities, Party, loadoutOverrides);
        if (resources.TrackResources) ResourceSignals = new(Loadouts.SquadActorKeys);
        Hits = new(resources.Identities, resources.DamageUnits, resources.SkillProfile,
            resources.CharacterName, resources.EnemyName, resources.SkillName, Entities, Packets, Party);
        Buffs = new(resources.BuffMappings, resources.BuffRoots, resources.BuffNumbers,
            key => key is null ? null : resources.CharacterName(key),
            key => key is null ? null : resources.EnemyName(key), Party);
        buffPackets = new(Buffs, resources.EffectApprovalFactory?.Invoke() ?? resources.EffectApproval);
        dynamics = new(Buffs, resources.Metadata);
        lifecycle = new(Hits, Buffs);
    }
}
