using System.Text.Json.Nodes;
using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Runtime.Configuration.SettingsData;
using static EndfieldLogs.Runtime.Endaxis.AxisProject;

namespace EndfieldLogs.Runtime.Endaxis;

internal sealed class AxisActor(string id, AxisOperator definition, AxisPanel panel)
{
    public string Id { get; } = id;
    public AxisOperator Definition { get; } = definition;
    public AxisPanel Panel { get; } = panel;
    public string Key => Definition.Key;
    public double Damage, Credit, DirectCredit, Peak;
    public int Hits, Crits;
    public TeamEnergyTotals Energy { get; } = new();
}

internal sealed record AxisCast(AxisActor Actor, string Id, string Key, AxisSkill Skill, int Frame, int Level, JsonObject Input)
{
    public int End = int.MaxValue;
    public int Index;
    public double Progress;
    public bool Interrupted;
    public double Value(double[] values) => values[Math.Min(values.Length, Level) - 1];
}

/// <summary>一次方案运行独占时钟、队伍和战场。按帧处理输入、命中和资源，不访问实战会话。</summary>
internal sealed class AxisSimulation
{
    private readonly JsonObject scene;
    private readonly AxisRules rules;
    private readonly CancellationToken token;
    private readonly AxisCombat combat;
    private readonly int start, end;
    private readonly double capacity, regen;
    private double sp;
    private int sequence, recoveryStart;
    private readonly Dictionary<string, AxisActor> actors = [];
    private readonly List<AxisCast> casts = [];
    private readonly HashSet<string> issues = [];
    private readonly List<EvidenceObject> points = [], energy = [], resources = [];
    private string? current;
    private double Ms(int frame) => Milliseconds(frame - start);

    internal AxisSimulation(JsonObject scene, AxisRules rules, CancellationToken token)
    {
        this.scene = scene;
        this.rules = rules;
        this.token = token;
        var battle = scene["battle"]!;
        var range = battle["simulationRange"];
        start = range.Int("startFrame");
        end = range.Int("endFrame", battle.Int("durationFrames"));
        if (start < -battle.Int("prepFrames") || end <= start || end > battle.Int("durationFrames"))
            throw new InvalidDataException("模拟帧区间无效");
        var settings = battle["resourceRules"];
        capacity = settings.Num("maxSp", 300);
        regen = settings.Num("spRecoveryPerSecond", 8);
        if (capacity is <= 0 or > 100000 || regen is < 0 or > 100000) throw new InvalidDataException("技力参数超出范围");
        sp = Math.Clamp(settings.Num("initialSp", 200), 0, capacity);
        combat = new(scene, start, end, Warn);
    }

    private void Warn(string message) => issues.Add(message);

    private void Plan()
    {
        foreach (var track in scene.Items("tracks"))
        {
            var op = track["operator"];
            if (op == null) continue;
            var slug = op.Str("operatorSlug");
            var definition = AxisRules.BySlug(slug);
            if (definition == null || actors.Values.Any(a => a.Key == definition.Key))
            {
                Warn($"未支持或重复的干员 {slug}，已跳过该轨道");
                continue;
            }
            var actor = new AxisActor(track.Str("id"), definition, new(definition, track, rules, Warn));
            actors.Add(actor.Id, actor);
            current ??= actor.Id;

            foreach (var cast in track.Items("skillCasts").OrderBy(c => c["placement"].Int("startFrame")))
            {
                token.ThrowIfCancellationRequested();
                var source = cast["source"];
                var key = source.Str("skillKey");
                var frame = cast["placement"].Int("startFrame");
                if (frame > end) continue;
                if (source.Str("kind") != "operatorSkill" || !definition.Skills.TryGetValue(key, out var skill)
                    || source.Str("skillGroupKey") != skill.Group)
                {
                    Warn($"{frame}F 未支持动作 {source.Str("kind")} {key}");
                    continue;
                }
                var level = Math.Clamp(op?["skillLevels"].Int(skill.Action, 12) ?? 12, 1, 12);
                var next = new AxisCast(actor, cast.Str("id"), key, skill, frame, level, cast);
                if (skill.Indirect && skill.Hits.Length > 0) Warn(key + " 按单目标近身时序估算基础命中，未模拟全部条件。");
                if (skill.Hits.Length == 0) Warn(key + " 仅展示动作，未识别直接命中");
                casts.Add(next);
            }
        }
        if (actors.Count == 0) throw new InvalidDataException("没有可模拟的内置干员");
        if (scene["level"].Str("kind") != "singleEnemy") throw new InvalidDataException("当前支持单敌人方案");
        if (scene.Items("connections").Any() || scene["mechanics"].Items("selections").Any())
            Warn("暂未模拟动作连线及自定义机制。");
        if (scene.Items("markers").Any(m => m.Str("kind") != "controlSwitch")) Warn("仅处理主控切换标记。");
        Warn("本地估算按动作帧计算，同轨后续释放会打断前一动作。暂未完整模拟时间膨胀曲线、命中停顿、冷却、连携条件和终结技能量限制。");
        Warn("未完整模拟潜能、天赋、召唤物、持续伤害及条件分支。未识别的增益不参与贡献分配。");
    }

    private void Switch(string id)
    {
        if (!actors.ContainsKey(id)) { Warn($"未匹配主控轨道 {id}"); return; }
        current = id;
    }

    private void ChangeSp(int frame, double delta, AxisCast? source)
    {
        var heavy = source?.Skill.Action is "basicAttack" or "finisher";
        if (delta > 0 && source != null && !heavy)
            combat.Recover(source.Actor, frame, ++sequence);
        var before = sp;
        sp = Math.Clamp(sp + delta, 0, capacity);
        if (frame < start || sp == before) return;
        var line = ++sequence;
        points.Add(Make(("time_ms", Ms(frame)), ("value", sp), ("line_no", line), ("source", source == null ? "autoRecovery" : "skill")));
        if (source == null) return;
        var kind = delta < 0 ? "spent" : heavy ? "heavy_execution" : "recovered";
        source.Actor.Energy.Add(kind, Math.Abs(sp - before));
        energy.Add(Make(("ts_ms_from_start", Ms(frame)), ("character_key", source.Actor.Key), ("skill_key", source.Key),
            ("line_no", line), ("kind", kind), ("amount", Math.Abs(sp - before))));
        resources.Add(Make(("frame", frame), ("sequence", line), ("event", "SpChanged"), ("delta", sp - before), ("value", sp),
            ("source", source.Actor.Key), ("skill", source.Key)));
    }

    internal AxisResult Run()
    {
        Plan();
        var markers = scene.Items("markers").Where(m => m.Str("kind") == "controlSwitch").ToLookup(m => m.Int("frame"));
        var auto = scene["battle"]?["automaticControlSwitches"]?.GetValue<bool>() ?? true;
        var actions = casts.ToLookup(c => c.Frame);
        var clock = new AxisClock();
        int processed = 0;
        for (int frame = -scene["battle"].Int("prepFrames"); frame <= end; frame++)
        {
            token.ThrowIfCancellationRequested();
            // The range filters output only. Carry prior recovery and stagger into its first frame.
            if (frame > recoveryStart) ChangeSp(frame, regen / Fps * clock.Speed(frame), null);
            if (frame == start)
            {
                if (points.Count == 0) points.Add(Make(("time_ms", 0), ("value", sp)));
                combat.BeginStatistics();
            }
            foreach (var marker in markers[frame]) Switch(marker["owner"].Str("trackId"));
            foreach (var cast in actions[frame])
            {
                clock.Begin(cast);
                combat.Begin(cast, ++sequence);
                if (auto && current != cast.Actor.Id && cast.Skill.Action is "basicAttack" or "finisher" or "plungingAttack")
                    Switch(cast.Actor.Id);
                if (cast.Skill.Cost > 0)
                {
                    if (sp < cast.Skill.Cost) Warn($"{frame}F 技力不足，仍按方案执行 {cast.Key}");
                    ChangeSp(frame, -cast.Skill.Cost, cast);
                    recoveryStart = frame + 15;
                }
            }
            combat.Advance(frame, clock.Speed(frame), ref sequence, resources);
            foreach (var (cast, hit) in clock.Advance(frame))
            {
                if (++processed > 50000) throw new InvalidDataException("方案命中数超过上限");
                var spentLayers = combat.Resolve(cast, hit, frame, ref sequence, resources);
                var yields = cast.Skill.Recovery;
                if (yields.Length == 1 && cast.Index == cast.Skill.Hits.Length && current == cast.Actor.Id)
                    ChangeSp(frame, yields[0], cast);
                if (yields.Length == 4 && hit.Status == "Fracture" && spentLayers > 0)
                    ChangeSp(frame, yields[spentLayers - 1], cast);
                if (yields.Length == 4 && cast.Skill.Action == "comboSkill" && cast.Index <= 3)
                    ChangeSp(frame, yields[cast.Index == 3 ? 3 : cast.Index - 1], cast);
                if (cast.Skill.Action == "finisher" && cast.Index == cast.Skill.Hits.Length) ChangeSp(frame, combat.FinisherRecovery, cast);
            }
        }
        if (points.Count == 0 || EndaxisExport.Number(points[^1], "time_ms") < Ms(end))
            points.Add(Make(("time_ms", Ms(end)), ("value", sp)));
        return Result();
    }

    private AxisResult Result()
    {
        double seconds = Math.Max(0, combat.LastDamage - start) / (double)Fps;
        double? Rate(double n) => seconds > 0 ? n / seconds : null;
        var participants = actors.Values.Select(a => Make(("character_key", a.Key), ("character_name", a.Definition.Slug),
            ("total_damage", a.Damage), ("total_rd", a.Credit), ("energy", a.Energy.Export()),
            ("rdmg_sources", new RDamageSources(a.DirectCredit, a.Credit - a.DirectCredit).Export()), ("hit_count", a.Hits), ("max_hit", a.Peak),
            ("crit_rate", combat.Sampled && a.Hits > 0 ? (double)a.Crits / a.Hits : null), ("dps", Rate(a.Damage)), ("rdps", Rate(a.Credit))));
        var rows = casts.Where(c => c.End >= start).OrderBy(c => c.Frame).Select(c => Make(("axis_cast_id", c.Id),
            ("character_key", c.Actor.Key), ("skill_key", c.Key), ("category", c.Skill.Category), ("frame", c.Frame),
            ("ts_ms_from_start", Math.Max(0, Ms(c.Frame))), ("end_ms_from_start", Ms(Math.Min(c.End, end))),
            ("ended_by", c.End > end ? "SimulationEnd" : c.Interrupted ? "SkillInterrupted" : "SkillEnded")));
        var total = actors.Values.Sum(a => a.Damage);
        var snapshot = Make(("battle", Make(("dungeon_name", "Endaxis · " + scene.Str("name")), ("duration_ms", Ms(end)),
            ("total_damage", total), ("total_dps", Rate(total)), ("axis_seconds", seconds), ("axis_start", start))),
            ("participants", participants), ("casts", rows), ("axis_resources", resources),
            ("timeline_events", combat.Events()), ("axis_capacity", capacity), ("axis_sp", points),
            ("axis_poise", combat.PoisePoints), ("energy_events", energy));
        var mode = combat.Sampled ? "随机" : "期望";
        return new($"{scene.Str("name")} · 本地估算 · {mode} · {actors.Values.Sum(a => a.Hits)} 次命中",
            [.. issues], AxisSnapshot.Build(snapshot));
    }
}
