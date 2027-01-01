using System.Text.Json;
using System.Text.Json.Nodes;
using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Runtime.Configuration.SettingsData;
using static EndfieldLogs.Runtime.Endaxis.AxisProject;

namespace EndfieldLogs.Runtime.Endaxis;

/// <summary>单目标结算。先处理命中携带的异常，再按实际生效的易伤来源调用实战分配器。</summary>
internal sealed class AxisCombat
{
    private readonly int start, end;
    private readonly JsonNode? enemy;
    private readonly string target;
    private readonly double defense, defenseFactor;
    private readonly bool stopAtDeath;
    private double health, poise;
    private readonly AxisCritical critical;
    private readonly AxisEffects effects;
    private readonly List<EvidenceObject> hits = [];
    private readonly Queue<(int Frame, AxisCast Cast, double Scale)> pending = [];
    private readonly double maxHealth;
    private readonly int brokenFrames;
    private readonly double maxPoise;
    private int recoverAt = int.MaxValue;
    internal List<EvidenceObject> PoisePoints { get; } = [];
    internal int LastDamage { get; private set; }
    internal bool Sampled => critical.Sampled;
    internal double FinisherRecovery => enemy?["stagger"].Num("finisherSpRecovery", 100) ?? 100;

    internal AxisCombat(JsonObject scene, int start, int end, Action<string> warn)
    {
        this.start = LastDamage = start;
        this.end = end;
        var entry = scene["level"]?["enemy"];
        target = entry.Str("id", "enemy");
        enemy = entry?["enemy"]?["editable"];
        if (enemy == null || entry?["enemy"]?["source"].Str("kind") != "custom")
            warn("未配置自定义敌人，未填写的防御按 100、抗性按 0 处理。");
        maxHealth = health = enemy.Num("hp", 100000);
        brokenFrames = Math.Clamp(enemy?["stagger"].Int("brokenDurationFrames", 300) ?? 300, 1, MaxFrames);
        maxPoise = poise = enemy?["stagger"].Num("maximum", 300) ?? 300;
        defense = enemy.Num("defense", 100);
        defenseFactor = defense >= 0 ? 100 / (100 + defense) : 2 - Math.Pow(.99, -defense);
        stopAtDeath = scene["battle"]?["enemyAutomaticDeath"]?.GetValue<bool>() == true;
        critical = new(scene["battle"]!, target);
        effects = new(warn);
    }

    internal void BeginStatistics() =>
        PoisePoints.Add(Make(("time", 0), ("value", poise), ("actor", target), ("change", 0)));

    internal IEnumerable<EvidenceObject> Events() => hits.Concat(effects.Events(start, end, target))
        .OrderBy(r => EndaxisExport.Number(r, "sequence"));

    internal void Advance(int frame, double speed, ref int sequence, List<EvidenceObject> resources)
    {
        effects.Advance(frame, speed);
        if (frame == recoverAt)
        {
            poise = maxPoise;
            if (frame >= start) PoisePoints.Add(Make(("time", Milliseconds(frame - start)), ("value", poise),
                ("actor", target), ("change", poise)));
        }
        while (pending.TryPeek(out var hit) && hit.Frame <= frame)
        {
            pending.Dequeue();
            if (!stopAtDeath || health > 0)
                Damage(hit.Cast, "Pulse", hit.Scale, frame, false, ++sequence, resources, true);
        }
    }

    internal void Recover(AxisActor actor, int frame, int seq) => effects.Combo(actor, frame, seq);

    internal void Begin(AxisCast cast, int sequence) => effects.Begin(cast, sequence);

    internal int Resolve(AxisCast cast, AxisImpact impact, int frame, ref int sequence, List<EvidenceObject> resources)
    {
        if (stopAtDeath && health <= 0) return 0;
        var actor = cast.Actor;
        var spent = effects.PhysicalLayers(frame);
        var reaction = effects.Apply(cast, impact, frame, ++sequence);
        if (reaction > 0)
        {
            var proc = effects.PhysicalReaction(actor, impact.Status, spent, frame, ++sequence);
            AxisBonus? bonus = null;
            if (impact.Status == "Crush" && effects.Detonate(frame) is { } thunder)
            {
                pending.Enqueue((frame + 3, thunder.Cast, thunder.Scale));
                bonus = new(thunder.Cast.Actor, thunder.CrushBonus, "chr_0037_minghe_specialfracture_thunderskill", "reaction");
            }
            Damage(cast, "Physical", reaction, frame, true, ++sequence, resources, extra: bonus,
                beforeFracture: impact.Status == "Fracture");
            if (proc > 0) Damage(cast, "Physical", proc, frame, false, ++sequence, resources, true);
        }
        var scale = cast.Value(impact.Scale);
        if (actor.Definition.Slug == "chen-qianyu" && actor.Panel.Potential >= 3 &&
            cast.Skill.Action is "battleSkill" or "comboSkill" or "ultimate") scale *= 1.1;
        if (scale > 0 && (!stopAtDeath || health > 0))
            Damage(cast, impact.Element, scale, frame, false, ++sequence, resources);
        var loss = Math.Min(poise, cast.Value(impact.Poise) + (reaction > 0 && impact.Status is "Airborne" or "KnockDown" ? 10 : 0));
        if (loss > 0)
        {
            poise -= loss;
            if (poise <= 0) recoverAt = frame + brokenFrames;
            if (frame >= start) PoisePoints.Add(Make(("time", Milliseconds(frame - start)), ("value", poise),
                ("actor", target), ("change", -loss)));
        }
        return spent;
    }

    private void Damage(AxisCast cast, string element, double scale, int frame, bool reaction,
        int line, List<EvidenceObject> resources, bool gear = false,
        AxisBonus? extra = null, bool beforeFracture = false)
    {
        var actor = cast.Actor;
        var panel = actor.Panel;
        var kind = element switch { "Pulse" => "electric", "Fire" => "heat", "Natural" => "nature", "Cryst" => "cryo", _ => "physical" };
        var resistance = enemy?["resistances"].Num(kind) ?? 0;
        var action = reaction || gear ? "" : cast.Skill.Action;
        var attackPower = effects.Attack(actor, frame);
        var basis = attackPower * scale;
        var damageBonus = panel.Bonus(element, action) + effects.DamageBonus(actor, element, frame);
        if (actor.Definition.Slug == "chen-qianyu" && panel.Potential > 0 && health < maxHealth / 2) damageBonus += .2;
        if (cast.Key == "chr_0031_mifu_normalskill_3" && !reaction)
        {
            reaction = true;
            basis *= 1 + Math.Min(2, panel.Talent) * .1;
        }
        if (reaction) basis *= (1 + (panel.Level - 1) / 392d) * (1 + effects.Intensity(actor, frame) / 100);
        if (action == "finisher") basis *= enemy.Num("finisherMultiplier", 1);
        var (factor, crit) = critical.Roll(cast, panel);
        var attack = basis * defenseFactor * Math.Max(0, 1 - resistance / 100);
        var bonuses = effects.Bonuses(element, frame, beforeFracture);
        var allocation = new AxisAllocation(actor, extra.HasValue ? bonuses.Append(extra.Value) : bonuses);
        var multiplier = allocation.Multiplier(damageBonus);
        var value = attack * factor * multiplier;
        if (!double.IsFinite(value) || value < 0) throw new InvalidDataException("敌人或干员属性无效");
        health = Math.Max(0, health - value);
        if (frame < start) return;
        var credits = allocation.Allocate(value);
        actor.Damage += value;
        actor.Hits++;
        if (crit) actor.Crits++;
        actor.Peak = Math.Max(actor.Peak, value);
        LastDamage = frame;
        hits.Add(Make(("event_type", "damage"), ("lane_type", "skill"), ("axis_cast_id", cast.Id),
            ("event_key", cast.Key), ("source_character_key", actor.Key), ("target_actor_id", target),
            ("target_character_key", "enemy"), ("target_character_name", "敌人"), ("damage_element", element.ToLowerInvariant()),
            ("frame", frame), ("sequence", line), ("ts_ms_from_start", Milliseconds(frame - start)), ("value", value),
            ("rdps_basis_value", value), ("rdps_contributions", credits),
            ("axis_calculation", Make(("skillMultiplier", scale * 100), ("attack", attackPower), ("defense", defense),
                ("enemyResistance", resistance), ("isCritical", crit), ("criticalMultiplier", factor),
                ("physicalReaction", reaction), ("damageMultiplier", multiplier), ("remainingHealth", health)))));
        resources.Add(Make(("frame", frame), ("sequence", line), ("event", "DamageApplied"), ("source", actor.Key),
            ("target", target), ("value", health), ("delta", -value), ("skill", cast.Key)));
    }

}

internal sealed class AxisCritical(JsonNode battle, string target)
{
    private readonly Dictionary<string, uint> streams = [];
    private readonly Dictionary<string, int> ordinals = [];
    internal bool Sampled { get; } = battle["random"].Str("mode") == "sampled";

    internal (double Factor, bool Critical) Roll(AxisCast cast, AxisPanel panel)
    {
        bool? forced = null;
        if (battle["hitCriticalOverrides"] is JsonObject overrides)
        {
            var index = ordinals.GetValueOrDefault(cast.Id);
            ordinals[cast.Id] = index + 1;
            var key = JsonSerializer.Serialize(new object[] { new[] { "action", cast.Actor.Id, cast.Id },
                new object[] { "hit", cast.Actor.Id, target, index } });
            forced = overrides[key]?.GetValue<bool>();
        }
        if (!Sampled && !forced.HasValue) return (1 + panel.Crit * panel.CritBonus, false);
        var roll = Sampled && panel.Crit > 0 && Next(cast) < panel.Crit;
        var crit = forced ?? roll;
        return (crit ? 1 + panel.CritBonus : 1, crit);
    }

    private double Next(AxisCast cast)
    {
        var seed = cast.Input["simulationInputs"]?["randomSeed"];
        var stream = seed == null ? "critical:global" : "critical:cast:" + cast.Id;
        unchecked
        {
            if (!streams.TryGetValue(stream, out uint state))
            {
                state = (uint)(seed?.Deserialize<long>() ?? battle["random"]?["globalSeed"]?.Deserialize<long>() ?? 0);
                foreach (char unit in stream) state = (state ^ unit) * 16777619;
            }
            uint x = streams[stream] = state + 0x6d2b79f5;
            x = (x ^ (x >> 15)) * (x | 1);
            x ^= x + (x ^ (x >> 7)) * (x | 61);
            return (x ^ (x >> 14)) / 4294967296d;
        }
    }
}
