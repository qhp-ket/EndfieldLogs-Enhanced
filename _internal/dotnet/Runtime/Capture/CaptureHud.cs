using System.Diagnostics;
using System.Numerics;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Models;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Tracing;
using EndfieldLogs.Runtime.Vision;

namespace EndfieldLogs.Runtime.Capture;

// Small, optional, read-only observers of live game messages. No writes to trace or analysis state.
internal sealed class CaptureHud(Func<BuffDurations> loadTimers, TimeProvider? timeProvider = null)
{
    internal CaptureHud(ResourceFiles files, TimeProvider? timeProvider = null)
        : this(() => BuffDurations.Load(files), timeProvider) { }

    private readonly object gate = new();
    private readonly Dictionary<string, int> potentials = [];
    private readonly Dictionary<string, ChargeSample> samples = [];
    private readonly HashSet<BigInteger> modifiers = [];
    private readonly HudClock clock = new();
    private readonly UltimateEfficiency efficiency = new();
    private readonly Dictionary<string, (double Mono, long GameTime)> casts = [];
    private long Now => (timeProvider ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
    private VisionMember[] team = [];
    private string? controlId;
    private EvidenceObject? lastTimers;
    private Dictionary<BigInteger, BuffChange> waiting = [];
    private Dictionary<BigInteger, BuffChange> draining = [];
    private Task<BuffDurations>? loading;
    private int generation, activeGeneration = -1;
    private bool overflow;
    private volatile HudModules demand;
    private int bagRows, bagBlocks, bagValues, entities, entityBlocks, observations, deltas;

    public void Request(HudModules modules)
    {
        lock (gate)
        {
            if ((modules & HudModules.Buffs) == 0 && (demand & HudModules.Buffs) != 0)
            {
                generation++; waiting.Clear(); overflow = false; lastTimers = null;
                if (loading?.IsCompleted == true) loading = null;
            }
            if ((modules & HudModules.Buffs) != 0) loading ??= Task.Run(loadTimers);
            if ((modules & HudModules.Ultimate) == 0) { samples.Clear(); casts.Clear(); }
            demand = modules;
        }
    }

    public void Reset()
    {
        lock (gate)
        {
            generation++; waiting.Clear(); overflow = false; samples.Clear(); modifiers.Clear(); potentials.Clear();
            clock.Reset(); efficiency.Reset(); controlId = null; team = []; lastTimers = null; casts.Clear();
            bagRows = bagBlocks = bagValues = entities = entityBlocks = observations = deltas = 0;
        }
    }

    public void Observe(BattleLogEvent value)
    {
        switch (value.EventType)
        {
            case "SC_GAME_TIME_FREEZE_START_RSP":
            case "SC_GAME_TIME_FREEZE_END_RSP":
                if (value.Payload.GetValueOrDefault("in_time_freeze") is bool frozen)
                    lock (gate) clock.SetPaused(frozen, value.TimestampMs);
                break;
            case "SC_SELF_SCENE_INFO":
                lock (gate) { controlId = null; efficiency.Scene(value.Payload); }
                break;
            case "SC_SYNC_ATTR":
                lock (gate) efficiency.Sync(value.Payload);
                break;
            case "BattleOpUpdateAtbInfo":
                if (TraceData.Id(TraceData.Value(value.Payload.GetValueOrDefault("owner_id"))) is { } owner && owner > 0)
                    lock (gate) controlId = TraceData.I(owner);
                break;
        }
    }

    public void SkillStarted(BigInteger caster, string skill)
    {
        // Follow the base cast only. Its extra attacks can continue long after charging has resumed.
        if ((demand & HudModules.Ultimate) == 0 || caster <= 0 ||
            !skill.EndsWith("_ultimate_skill", StringComparison.Ordinal)) return;
        lock (gate)
        {
            string id = TraceData.I(caster);
            if (team.Any(m => m.BattleId == id && skill == m.CharacterKey + "_ultimate_skill"))
                casts[id] = (Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, clock.Time(Now));
        }
    }

    public void Bag(string key, int potential, bool present, double? charge)
    {
        lock (gate)
        {
            potentials[key] = potential;
            bagRows++;
            if (present) bagBlocks++;
            if (charge is > 0 && double.IsFinite(charge.Value)) bagValues++;
            // A bag snapshot may be old. Only use it to learn ranks and diagnose field presence.
        }
    }

    public void Entity(BigInteger? id, long timestamp, bool present, double? charge, double? delta)
    {
        if ((demand & HudModules.Ultimate) == 0) return;
        lock (gate)
        {
            entities++;
            if (present) entityBlocks++;
            if (delta is double change && double.IsFinite(change) && change != 0) deltas++;
            if (charge is not > 0 || !double.IsFinite(charge.Value)) return;
            observations++;
            var age = Now - timestamp;
            if (age is < 0 or > 200 || id is null || id.Value <= 0) return;
            string key = TraceData.I(id);
            double observed = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency - age / 1000d;
            if (samples.TryGetValue(key, out var last) && last.Mono >= observed) return;
            if (samples.Count >= 64) samples.Remove(samples.MinBy(pair => pair.Value.Mono).Key);
            samples[key] = new(charge.Value, observed);
        }
    }

    public void Buff(BuffChange change)
    {
        // Keep cost modifiers even when the overlay is opened after a stage has started.
        const string costChange = "buff_cc_chr_ult_sp_cost_increase_instance";
        if ((demand & HudModules.Buffs) == 0 && change.Values is not null && change.Template != costChange) return;
        lock (gate)
        {
            if (change.Values is null) modifiers.Remove(change.Instance);
            else if (change.Template == costChange && modifiers.Count < 128) modifiers.Add(change.Instance);
            if ((demand & HudModules.Buffs) == 0) return;
            change = change with { Timestamp = clock.Time(change.Timestamp) };
            if (waiting.TryGetValue(change.Instance, out var previous))
            {
                if (previous.Timestamp > change.Timestamp) return;
            }
            else if (waiting.Count >= 512)
            {
                // An end must never be dropped while its start is still displayed.
                waiting.Clear(); overflow = true;
            }
            // TraceBridge can update a blackboard after publishing it. Keep the snapshot independent.
            waiting[change.Instance] = change.Values is null ? change :
                change with { Values = new Dictionary<string, double>(change.Values, StringComparer.Ordinal) };
        }
    }

    // Only the presentation owner consumes these updates. No catalog lookups or row sorting on the packet thread.
    public EvidenceObject? Timers(string? visualId = null)
    {
        if ((demand & HudModules.Buffs) == 0) return null;
        int version; bool lost; BuffDurations timers;
        long now; VisionMember[] squad; string? active;
        lock (gate)
        {
            if (loading is not { IsCompletedSuccessfully: true })
                return TraceData.Make(("rows", Array.Empty<object>()), ("status", loading?.IsFaulted == true ? "效果数据不可用" : "读取效果数据…"));
            if (clock.Paused && lastTimers is not null) return lastTimers;
            now = clock.Time(Now);
            squad = team;
            if (visualId != null && squad.Any(m => m.BattleId == visualId)) controlId = visualId;
            active = controlId == null ? null : squad.FirstOrDefault(m => m.BattleId == controlId)?.CharacterKey;
            version = generation; lost = overflow; overflow = false;
            timers = loading.Result;
            (waiting, draining) = (draining, waiting);
        }
        try
        {
            if (lost || activeGeneration != version) { timers.Clear(); activeGeneration = version; }
            foreach (var item in draining.Values) timers.Observe(item);
            var result = timers.Snapshot(now, squad, active);
            lock (gate) return version == generation ? lastTimers = result : null;
        }
        finally { draining.Clear(); }
    }

    public HudCalibration Read(VisionMember[] squad)
    {
        lock (gate)
        {
            for (int i = 0; i < squad.Length; i++)
                if (potentials.TryGetValue(squad[i].CharacterKey, out var rank)) squad[i] = squad[i] with { Potential = rank };
            team = squad;
            if ((demand & HudModules.Ultimate) == 0)
                return clock.Paused ? HudCalibration.Empty with { Paused = true } : HudCalibration.Empty;
            var latest = new Dictionary<string, ChargeSample>();
            foreach (var member in squad)
                if (member.BattleId is string id && samples.TryGetValue(id, out var sample)) latest[id] = sample;
            string text = $"实体事件 {entities} · 含数值块 {entityBlocks} · 正充能 {observations} · 非零变化 {deltas}　" +
                $"角色同步 {bagRows} · 含战斗信息 {bagBlocks} · 正充能 {bagValues}";
            if (modifiers.Count > 0) text += "　检测到上限变化，显示百分比";
            // Use game time for expiry, but keep the monotonic timestamp to order casts and charge samples.
            var cutoff = clock.Time(Now) - 3000;
            Dictionary<string, double>? recent = null;
            foreach (var (id, cast) in casts)
            {
                if (cast.GameTime < cutoff) casts.Remove(id);
                else (recent ??= [])[id] = cast.Mono;
            }
            return new(latest, modifiers.Count > 0, text, clock.Paused, recent, Efficiency: efficiency.Snapshot);
        }
    }
}
