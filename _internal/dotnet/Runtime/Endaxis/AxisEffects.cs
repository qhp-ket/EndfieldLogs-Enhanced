using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Runtime.Configuration.SettingsData;
using static EndfieldLogs.Runtime.Endaxis.AxisProject;

namespace EndfieldLogs.Runtime.Endaxis;

internal readonly record struct AxisBonus(AxisActor Owner, double Rate, string Effect, string Zone = "taken");

/// <summary>状态的层数、施加人和持续区间也用于生成 BUFF 轨道。</summary>
internal sealed class AxisEffects(Action<string> warn)
{
    private sealed record Window(string Key, AxisActor Owner, int Frame, int Sequence, int Layers, double Rate, bool Allied)
    {
        internal int End;
    }
    private readonly List<Window> windows = [];
    private Window? physical, element, fracture, conduct, vulnerable, intensity, combo;
    private readonly Dictionary<string, int> lastSetHit = [];
    private sealed class Personal
    {
        internal Window? WeaponAttack, WeaponSpell, WeaponPhysical, WeaponArts, SetPhysical, SetSpell, Chen;
    }
    private readonly Dictionary<string, Personal> personal = [];
    private Personal For(AxisActor actor)
    {
        if (!personal.TryGetValue(actor.Id, out var state)) personal[actor.Id] = state = new();
        return state;
    }
    // 演出减速影响世界状态的到期帧，施放时序仍采用工程绝对帧。
    private double clockFraction;
    internal void Advance(int frame, double speed)
    {
        clockFraction += speed;
        if (clockFraction >= 1) { clockFraction -= 1; return; }
        void Delay(Window? window)
        {
            if (window != null && window.End >= frame) window.End++;
        }
        Delay(physical); Delay(element); Delay(conduct); Delay(fracture); Delay(thunder);
        Delay(vulnerable); Delay(intensity); Delay(combo);
        foreach (var actor in personal.Values)
        {
            Delay(actor.Chen); Delay(actor.WeaponAttack); Delay(actor.WeaponArts); Delay(actor.WeaponPhysical);
            Delay(actor.WeaponSpell); Delay(actor.SetPhysical); Delay(actor.SetSpell);
        }
    }

    private Window? thunder;
    private AxisCast? thunderCast;

    private Window Add(string key, AxisActor actor, int frame, int seq, double seconds, double rate = 0,
        int count = 1, bool allied = false)
    {
        var window = new Window(key, actor, frame, seq, count, rate, allied) { End = frame + (int)Math.Round(seconds * Fps) };
        windows.Add(window);
        return window;
    }

    private static int Close(Window? current, int frame)
    {
        if (current == null || frame >= current.End) return 0;
        current.End = frame;
        return current.Layers;
    }

    private static double Active(Window? window, int frame, AxisActor actor) =>
        window != null && window.End > frame && window.Owner == actor ? window.Rate : 0;

    internal double Intensity(AxisActor actor, int frame) => actor.Panel.Intensity + Active(For(actor).WeaponArts, frame, actor)
        + (intensity != null && intensity.End > frame ? intensity.Rate : 0);
    internal double Attack(AxisActor actor, int frame) => actor.Panel.WithAttackBonus(Active(For(actor).WeaponAttack, frame, actor) + Active(For(actor).Chen, frame, actor));
    internal double DamageBonus(AxisActor actor, string elementType, int frame) => elementType == "Physical"
        ? Active(For(actor).SetPhysical, frame, actor) + Active(For(actor).WeaponPhysical, frame, actor)
        : Active(For(actor).WeaponSpell, frame, actor) + (elementType == "Pulse" ? Active(For(actor).SetSpell, frame, actor) : 0);

    internal void Begin(AxisCast cast, int sequence)
    {
        var actor = cast.Actor;
        if (cast.Key == "chr_0037_minghe_normalskill_2" && actor.Panel.Talent2 > 0)
        {
            Close(intensity, cast.Frame);
            intensity = Add("buff_chr_0037_minghe_talent_2_effectbuff", actor, cast.Frame, sequence, 20,
                actor.Panel.Talent2 == 2 ? 45 : 30, allied: true);
        }
    }

    internal int PhysicalLayers(int frame) => physical != null && physical.End > frame ? physical.Layers : 0;

    internal double Apply(AxisCast cast, AxisImpact impact, int frame, int seq)
    {
        var actor = cast.Actor;
        var panel = actor.Panel;
        var status = impact.Status;
        if (actor.Definition.Slug == "chen-qianyu" && panel.Talent > 0)
        {
            var count = Math.Min(5, Close(For(actor).Chen, frame) + 1);
            For(actor).Chen = Add("buff_chr_0005_chen_talent_0_1", actor, frame, seq, 10,
                count * (panel.Talent == 2 ? .08 : .04), count, true);
        }
        if (cast.Index == cast.Skill.Hits.Length && cast.Key == "chr_0031_mifu_combo_skill")
        {
            Close(vulnerable, frame);
            vulnerable = Add("buff_chr_0031_mifu_vulnerablephysic_comboskill", actor, frame, seq,
                panel.Potential > 0 ? 20 : 16, panel.Potential > 0 ? .1 : .05);
            if (panel.Weapon == "wpn_claym_0017")
                For(actor).WeaponArts = Add("buff_wpn_claym_0017", actor, frame, seq, panel.Trait("duration"), panel.Trait("phy_spell_up"), allied: true);
        }
        switch (status)
        {
            case "Airborne":
            case "KnockDown":
            case "Crush":
            case "Fracture":
                var layers = Close(physical, frame);
                if (layers == 0 || status is "Airborne" or "KnockDown")
                {
                    physical = Add("buff_physical_no_guard", actor, frame, seq, 20, count: Math.Min(layers + 1, 4));
                    return layers == 0 ? 0 : 1.2;
                }
                if (status == "Crush") return 1.5 * (1 + layers);
                return .5 * (1 + layers);
            case "Pulse":
            case "Fire":
            case "Cryst":
            case "Natural":
                var key = "buff_common_energy_shard_attached_" + status.ToLowerInvariant();
                var prior = Close(element, frame);
                if (prior == 0 || element?.Key == key)
                    element = Add(key, actor, frame, seq, 20, count: Math.Min(4, prior + 1));
                else if (status == "Pulse") Conduct(cast, frame, seq, prior);
                else warn("暂未完整模拟异色附着产生的法术异常。");
                break;
            case "Conduct":
                var level = 1;
                if (cast.Key == "chr_0037_minghe_normalskill_2")
                {
                    if (element?.Key == "buff_common_energy_shard_attached_pulse") level += Close(element, frame);
                    physical = Add("buff_physical_no_guard", actor, frame, seq, 20, count: Math.Min(4, 1 + Close(physical, frame)));
                }
                Conduct(cast, frame, seq, level);
                break;
        }
        return 0;
    }

    private double Enhance(AxisActor actor, int frame, int count)
    {
        var arts = Intensity(actor, frame);
        return (float)(.08 + .04 * count) * (1 + 2 * arts / (300 + arts));
    }

    private void Conduct(AxisCast cast, int frame, int seq, int count)
    {
        var actor = cast.Actor;
        var panel = actor.Panel;
        Close(conduct, frame);
        var minghe = actor.Definition.Slug == "minghe" && panel.Talent > 0;
        if (minghe)
        {
            var stacks = Math.Min(12, Close(thunder, frame) + count);
            thunder = Add("buff_chr_0037_minghe_thundertrigger", actor, frame, seq, 60, count: stacks);
            thunderCast = cast;
        }
        conduct = Add("buff_common_pulse_pulse_conduct_triggered_do", actor, frame, seq,
            6 * (1 + count), Enhance(actor, frame, count), count);
        if (panel.Weapon == "wpn_sword_0014")
            For(actor).WeaponSpell = Add("buff_wpn_sword_0014_magic_up_ex", actor, frame, seq,
                panel.Trait("duration"), panel.Trait("spell_dmg_up2"), allied: true);
        if (panel.Set == "suit_pulse_cryst01")
            For(actor).SetSpell = Add("buff_equipsuit_cpinflict_01_elecdamageadd", actor, frame, seq,
                panel.SetValue("duration"), panel.SetValue("pulse_dmg_up"), allied: true);
    }

    internal (AxisCast Cast, double Scale, double CrushBonus)? Detonate(int frame)
    {
        int stacks = Close(thunder, frame);
        if (stacks == 0 || thunderCast == null) return null;
        var actor = thunderCast.Actor;
        var panel = actor.Panel;
        var bonus = panel.Talent2 switch { 2 => .006, 1 => .004, _ => 0 };
        var scale = (panel.Talent == 2 ? 3.3 : 2.2) * stacks * (1 + Intensity(actor, frame) * bonus);
        return (thunderCast, scale, panel.Potential > 0 ? .4 : .2);
    }

    internal double PhysicalReaction(AxisActor actor, string status, int count, int frame, int seq)
    {
        var panel = actor.Panel;
        if (status == "Fracture")
        {
            Close(fracture, frame);
            fracture = Add("buff_physical_do_fracture", actor, frame, seq, 6 * (1 + count), Enhance(actor, frame, count), count);
        }
        if (panel.Weapon == "wpn_sword_0005")
        {
            var stacks = Math.Min((int)panel.Trait("max_stack"), 1 + Close(For(actor).WeaponAttack, frame));
            For(actor).WeaponAttack = Add("buff_wpn_sword_0005_atk_up_up", actor, frame, seq,
                panel.Trait("duration"), stacks * panel.Trait("atk_up2"), stacks, true);
        }
        if (status == "Crush" && panel.Weapon == "wpn_claym_0017")
            For(actor).WeaponPhysical = Add("buff_wpn_claym_0017_phy", actor, frame, seq,
                panel.Trait("duration2"), panel.Trait("phy_dmg_up2") + count * panel.Trait("atk_up_mult"), allied: true);
        if (status is "Crush" or "Fracture" && panel.Set == "suit_crush_fracture")
            For(actor).SetPhysical = Add("buff_equipsuit_crush_fracture_physicdamage", actor, frame, seq, panel.SetValue("duration"),
                count * panel.SetValue("phy_dmg_up_perstack"), allied: true);
        if (panel.Set != "suit_phy01" || frame < lastSetHit.GetValueOrDefault(actor.Id, int.MinValue)) return 0;
        lastSetHit[actor.Id] = frame + (int)(Fps * panel.SetValue("duration"));
        return panel.SetValue("atk_scale");
    }

    internal void Combo(AxisActor actor, int frame, int seq)
    {
        if (actor.Panel.Set != "suit_atb01") return;
        Close(combo, frame);
        combo = Add("buff_equipsuit_combosuit_01", actor, frame, seq, actor.Panel.SetValue("duration"),
            actor.Panel.SetValue("dmg_up"), allied: true);
    }

    internal IEnumerable<AxisBonus> Bonuses(string type, int frame, bool beforeFracture)
    {
        if (type == "Physical")
        {
            if (!beforeFracture && fracture != null && fracture.End > frame) yield return new(fracture.Owner, fracture.Rate, fracture.Key);
            if (vulnerable != null && vulnerable.End > frame) yield return new(vulnerable.Owner, vulnerable.Rate, vulnerable.Key, "vulnerable");
        }
        if (conduct != null && conduct.End > frame && (type != "Physical" ||
            conduct.Owner.Definition.Slug == "minghe" && conduct.Owner.Panel.Talent > 0))
            yield return new(conduct.Owner, conduct.Rate, conduct.Key);
        if (combo != null && combo.End > frame) yield return new(combo.Owner, combo.Rate, combo.Key, "damage");
    }

    internal IEnumerable<EvidenceObject> Events(int start, int end, string target)
    {
        foreach (var item in windows)
        {
            int from = Math.Max(start, item.Frame), to = Math.Min(end, item.End);
            if (to <= from) continue;
            yield return Make(("lane_type", "buff"), ("event_type", "buff"), ("event_key", item.Key),
                ("axis_layers", item.Layers), ("buff_uid", $"axis-{item.Sequence}-{item.Key}"), ("frame", item.Frame),
                ("sequence", item.Sequence), ("source_character_key", item.Owner.Key),
                ("target_character_key", item.Allied ? item.Owner.Key : "enemy"),
                ("target_actor_id", item.Allied ? item.Owner.Id : target),
                ("ts_ms_from_start", Milliseconds(from - start)), ("duration_ms", Milliseconds(to - from)));
        }
    }
}
