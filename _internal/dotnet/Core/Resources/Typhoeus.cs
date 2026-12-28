using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class Typhoeus
{
    internal const string Actor = "chr_0034_typhoea", Combo = Actor + "_combo_skill", AirCombo = Combo + "floating",
        Ult = Actor + "_ultimate_skill", AirUlt = Ult + "floating", Shot = Actor + "_floating_attack1_01_projhit",
        FreeShot = Actor + "_floating_attack5_01_projhit", ArrowField = "buff_" + Actor + "_combo_enemy_debuff",
        Energy = "buff_" + Actor + "_normal_skill_arrow_energy", Ammo = "buff_" + Actor + "_normal_skill_arrow_num",
        Consumption = Energy + "_buffer_2", Burst = "buff_common_natural_natural_triggered", Forced = Burst + "_typhoea";
    internal const string Volley = "typhoea_shot_start", ShotRate = "typhoea_shot_rate";

    internal static bool StartsVolley(string skill) => skill is Actor + "_floating_attack1" or Actor + "_floating_attack2"
        or Actor + "_floating_attack3" or Actor + "_floating_attack4" or Actor + "_floating_attack5";

    private static readonly Origin Native = new([Actor]);
    private readonly List<Origin> points = [];
    private readonly Queue<Origin> arrows = [];
    private readonly Dictionary<int,Origin> fields = [];
    private readonly Dictionary<string,Origin> bursts = [];
    private readonly Dictionary<string,string> forcedIds = [];
    private readonly Dictionary<string,Origin> consumed = [];
    private readonly Dictionary<string,Origin> triggers = [];
    private readonly Dictionary<string, double> shotRates = [];
    private double stamp = -1, cast = -1, reload = -1;
    private bool volleyStarted;
    private (string Target, Origin? Arrow)? firstTarget;
    private int gained, pendingConsumption;
    private Origin? combo;

    internal static bool Tracked(string key) => key is Energy or Ammo or ArrowField or Consumption or Burst or Forced;
    internal Origin? Effect(int line) => fields.GetValueOrDefault(line);

    private void Advance(double time, bool converting)
    {
        // A combo can immediately spend the last point in the same packet.
        if (stamp == time && !converting) return;
        // One simultaneous burst on several enemies generates only one point.
        if (triggers.Count > 0 && points.Count < 8) points.Add(Origin.Pool(triggers.Values,triggers.Count));
        foreach (var source in consumed.Values)
            if (points.Count < 8) points.Add(source);
        for (int i = Math.Min(1, triggers.Count) + consumed.Count; i < gained && points.Count < 8; i++) points.Add(Native);
        gained = pendingConsumption = 0;
        triggers.Clear();
        consumed.Clear();
        forcedIds.Clear();
        stamp = time;
    }

    internal void Observe(EvidenceObject row, ResourceProvenance book)
    {
        var key = Text(row,"event_key");
        if (key == Volley)
        {
            // A single air attack may launch projectiles at two different enemies.
            volleyStarted = true;
            shotRates.Clear();
            firstTarget = null;
            return;
        }
        if (key == ShotRate)
        {
            // The ammo buff's auto_enhance_rate controls arrow recovery, not damage.
            shotRates[Text(row,"target_actor_id")] = Number(row,"value");
            return;
        }
        if (!Tracked(key) && key is not (Combo or AirCombo or Ult or AirUlt)) return;
        var time = Number(row,"ts_ms");
        var target = Text(row,"target_actor_id");
        var bb = row.Get("bb_values") as EvidenceObject;
        Advance(time, key is Combo or AirCombo);
        if (key == Burst)
        {
            triggers[target] = book.Attached("natural",time) ?? new([""]);
            book.ClearEndedSpell(time);
            return;
        }
        if (key is not (Combo or AirCombo or Ult or AirUlt) && Text(row,"source_character_key") != Actor) return;
        switch (key)
        {
            case Energy:
                gained += Math.Max(1,Layers(Number(bb,"count")));
                break;
            case Consumption:
                // Actions 15/21 place this marker on the shooter. The following
                // damage action identifies the enemy whose natural layer was spent.
                pendingConsumption++;
                break;
            case Forced:
                forcedIds[target] = Text(row,"uid");
                // The passive generates fresh energy. Never feed old arrow ownership back into it.
                triggers[target] = Native;
                break;
            case Combo or AirCombo:
                volleyStarted = false;
                combo = Origin.Pool(points,8);
                cast = time;
                points.Clear();
                reload = time;
                arrows.Clear();
                for (var i = 0; i < 4; i++) arrows.Enqueue(combo);
                break;
            case Ult or AirUlt:
                volleyStarted = false;
                reload = -1;
                break;
            case Ammo when reload < 0 || time - reload > 3000:
                var amount = Math.Max(1,Layers(Number(bb,"count")));
                for (var i = 0; i < amount && arrows.Count < 4; i++) arrows.Enqueue(Native);
                break;
            case ArrowField when combo != null && time - cast <= 15000:
                fields[(int)Number(row,"line_no")] = combo;
                break;
        }
    }

    internal Origin? Direct(EvidenceObject hit, ResourceProvenance? victim = null)
    {
        var time = Number(hit,"ts_ms");
        var key = Text(hit,"skill_key");
        if (key is Actor + "_combo_01_projhit" or Actor + "_combo_02_projhit" or Actor + "_combo_persistentdamage")
            return time - cast <= 15000 ? combo : null;
        if (key == Forced) return bursts.GetValueOrDefault(Text(hit,"event_inst_id"));
        if (key is not (Shot or FreeShot)) return null;
        var action = Number(hit,"action_id");
        if (key == Shot ? action is not (24 or 25) : action is not (28 or 29)) return null;
        var target = Text(hit,"target_actor_id");
        Origin? arrow = null;
        if (key == Shot && action == 24)
        {
            // The explicit cast can cover at most two distinct targets. Never
            // group attacks by their timestamp or keep reusing an old arrow.
            if (volleyStarted && firstTarget is { } first && first.Target != target)
                arrow = first.Arrow;
            else if (arrows.TryDequeue(out var owner))
                arrow = owner;
            if (firstTarget != null) volleyStarted = false;
            firstTarget = (target, arrow);
        }
        if (stamp == time && pendingConsumption > 0 && !consumed.ContainsKey(target))
        {
            pendingConsumption--;
            consumed[target] = victim?.TakeNatural(time) ?? new([""]);
        }
        if (stamp == time && forcedIds.Remove(target,out var uid) && uid.Length > 0)
        {
            var calc = hit.Get("calc_bb_values") as EvidenceObject;
            var basis = Number(calc?.Get("4") as EvidenceObject,"total_damage_rate");
            var total = Number(calc?.Get("13") as EvidenceObject,"total_damage_rate");
            var extra = total > basis && basis > 0 ? 1 - basis / total : 0;
            bursts[uid] = Origin.Mix((arrow,1 - extra),(consumed.GetValueOrDefault(target),extra));
        }
        var rate = shotRates.GetValueOrDefault(Text(hit,"event_inst_id"));
        return arrow != null && rate > 1 ? arrow with { Fraction = 1 - 1 / rate } : null;
    }
}
