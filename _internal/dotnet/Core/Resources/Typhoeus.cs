using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class Typhoeus(ResourceClock clock = default)
{
    internal const string Actor = "chr_0034_typhoea", Combo = Actor + "_combo_skill", AirCombo = Combo + "floating",
        Ult = Actor + "_ultimate_skill", AirUlt = Ult + "floating", Shot = Actor + "_floating_attack1_01_projhit",
        FreeShot = Actor + "_floating_attack5_01_projhit", ArrowField = "buff_" + Actor + "_combo_enemy_debuff",
        Energy = "buff_" + Actor + "_normal_skill_arrow_energy", Ammo = "buff_" + Actor + "_normal_skill_arrow_num",
        Consumption = Energy + "_buffer_2", Burst = "buff_common_natural_natural_triggered", Forced = Burst + "_typhoea";
    internal const string Volley = "typhoea_shot_start", ShotRate = "typhoea_shot_rate";
    internal const string AmmoUse = "typhoea_arrow_spent", AmmoReset = "typhoea_arrows_reset";

    internal static bool StartsVolley(string skill) => skill is Actor + "_floating_attack1" or Actor + "_floating_attack2"
        or Actor + "_floating_attack3" or Actor + "_floating_attack4" or Actor + "_floating_attack5";

    private static readonly Origin Native = new([Actor]);
    private List<Origin> points = [];
    private Queue<Origin> arrows = [];
    private Dictionary<int,Origin> fields = [];
    private Dictionary<string,Origin> bursts = [];
    private Dictionary<string,string> forcedIds = [];
    private Dictionary<string,Origin> consumed = [];
    private InspirationGains gains = new();
    private Dictionary<string, double> shotRates = [];
    private double stamp = -1, cast = -1;
    private int energyLine, ammoEnd;
    private bool volleyStarted;
    private Origin? launched;
    private (string Target, Origin? Arrow)? firstTarget;
    private Origin? combo;

    internal static bool Tracked(string key) => key is Energy or Ammo or ArrowField or Consumption or Burst or Forced
        or Energy + "_buffer_1" or Energy + "_buffer_3";
    internal Origin? Effect(int line) => fields.GetValueOrDefault(line);

    // Both a full reset and a single shot can carry finish_layer_cnt=1.
    // The fifth attack is free and has none of the removal actions below.
    internal static string? Removal(EvidenceObject data)
    {
        if (Text(data,"template") != Ammo) return null;
        if (data.Get("force") is EvidenceBoolean { Value: true }) return AmmoReset;
        if (data.Get("origin") is not EvidenceObject origin)
            return Number(data,"reduce_layer") == 1 ? AmmoUse : null;
        var action = Number(origin,"action_id");
        var skill = Text(origin,"template_str_id");
        if (skill is "buff_" + Actor + "_passive_arrowrecover" or "buff_" + Actor + "_tutorial_clear_arrowandenergy")
            return AmmoReset;
        if (Number(origin,"finish_layer_cnt") != 1) return null;
        return (skill,action) switch
        {
            ("" or Actor + "_floating_attack1", 171 or 348 or 525 or 702 or 879) => AmmoUse,
            ("" or Actor + "_floating_attack2" or Actor + "_floating_attack3", 131 or 303 or 475 or 647 or 819) => AmmoUse,
            ("" or Actor + "_floating_attack4", 85 or 257 or 429 or 601 or 773) => AmmoUse,
            _ => null
        };
    }

    private void Advance(double time, bool converting)
    {
        // A combo can immediately spend the last point in the same game tick.
        if (stamp == time && !converting) return;
        gains.Apply(points, Native);
        consumed.Clear();
        forcedIds.Clear();
        stamp = time;
    }

    internal void End(EvidenceObject row)
    {
        var line = (int)Number(row, "line_no");
        if (line == energyLine)
        {
            // A reset can end a permanent stock without a combo.
            Advance(clock.End(row), true);
            points.Clear();
            energyLine = 0;
        }
        else if (ammoEnd > 0 && Number(row,"end_line_no") == ammoEnd)
        {
            // The last arrow can leave the counter before its projectile hits.
            if (volleyStarted && firstTarget == null && arrows.Count == 1) launched = arrows.Dequeue();
            arrows.Clear();
            ammoEnd = 0;
        }
    }

    internal void Observe(EvidenceObject row, ResourceProvenance book)
    {
        var key = Text(row,"event_key");
        if (key is AmmoUse or AmmoReset)
        {
            // This signal precedes the generic end of this same record.
            if (ammoEnd == Number(row,"line_no")) ammoEnd = 0;
            if (key == AmmoReset)
            {
                arrows.Clear();
                launched = null;
                volleyStarted = false;
                firstTarget = null;
            }
            else if (volleyStarted && firstTarget == null && launched == null && arrows.TryDequeue(out var paid))
                launched = paid;
            return;
        }
        if (key == Volley)
        {
            // A single air attack may launch projectiles at two different enemies.
            volleyStarted = true;
            launched = null;
            shotRates.Clear();
            consumed.Clear();
            forcedIds.Clear();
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
        if (Text(row, "source_character_key") == Actor && Number(row, "end_line_no") > 0)
        {
            if (key == Energy) energyLine = (int)Number(row, "line_no");
            if (key == Ammo) ammoEnd = (int)Number(row, "end_line_no");
        }
        if (row.Get("snapshot_update") is EvidenceBoolean { Value: true } && key != ArrowField) return;
        var time = clock.Time(row);
        var line = clock.Order(Number(row, "line_no"));
        var target = Text(row,"target_actor_id");
        var bb = row.Get("bb_values") as EvidenceObject;
        Advance(time, key is Combo or AirCombo);
        if (key == Burst)
        {
            // Sweetpie forces a burst without consuming an existing attachment.
            var direct = DirectSource(row);
            gains.Burst(line, target, direct ?? book.Attached("natural",time) ?? new([""]));
            if (direct == null) book.ClearEndedSpell(time);
            return;
        }
        if (key is not (Combo or AirCombo or Ult or AirUlt) && Text(row,"source_character_key") != Actor) return;
        switch (key)
        {
            case Energy:
                gains.ObserveStock(line, Layers(Number(bb,"count")), points.Count);
                break;
            case Energy + "_buffer_1" or Energy + "_buffer_3":
                gains.BurstGrant(line);
                break;
            case Consumption:
                // Actions 15/21 place this marker on the shooter. The following
                // damage action identifies the enemy whose natural layer was spent.
                gains.MarkConsumption(line);
                break;
            case Forced:
                forcedIds[target] = Text(row,"uid");
                // The passive generates fresh energy. Never feed old arrow ownership back into it.
                gains.Burst(line, target, Native);
                break;
            case Combo or AirCombo:
                volleyStarted = false;
                launched = null;
                combo = Origin.Pool(points,8);
                cast = time;
                energyLine = 0;
                points.Clear();
                // The permanent ammo counter uses Enhance. A reload only
                // fills free slots and does not replace unused arrows.
                while (arrows.Count < 4) arrows.Enqueue(combo with { Units = 1 });
                break;
            case Ult or AirUlt:
                volleyStarted = false;
                launched = null;
                break;
            case Ammo:
                var total = Layers(Number(bb,"count"));
                var amount = total > 0 ? total - arrows.Count : 1;
                for (var i = 0; i < amount && arrows.Count < 4; i++) arrows.Enqueue(Native with { });
                break;
            case ArrowField when combo != null && time - cast is >= 0 and <= 15000:
                fields[(int)Number(row,"line_no")] = combo;
                break;
        }
    }

    internal Origin? Direct(EvidenceObject hit, ResourceProvenance? victim = null)
    {
        var time = clock.Time(hit);
        var key = Text(hit,"skill_key");
        if (key is Actor + "_combo_01_projhit" or Actor + "_combo_02_projhit" or Actor + "_combo_persistentdamage")
            return time - cast is >= 0 and <= 15000 ? combo : null;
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
            else if (launched != null)
            {
                arrow = launched;
                launched = null;
            }
            else if (arrows.TryDequeue(out var owner))
                arrow = owner;
            if (firstTarget != null) volleyStarted = false;
            firstTarget = (target, arrow);
        }
        if (stamp == time && !consumed.ContainsKey(target) && gains.Consume(victim, time) is { } spent)
            consumed[target] = spent;
        if (stamp == time && forcedIds.Remove(target,out var uid) && uid.Length > 0)
        {
            var calc = hit.Get("calc_bb_values") as EvidenceObject;
            var basis = Number(calc?.Get("4") as EvidenceObject,"total_damage_rate");
            var total = Number(calc?.Get("13") as EvidenceObject,"total_damage_rate");
            var extra = total > basis && basis > 0 ? 1 - basis / total : 0;
            var layer = extra > 0 ? consumed.GetValueOrDefault(target) : null;
            bursts[uid] = Origin.Mix((arrow,1 - extra),(layer,extra)) with { Spends = [arrow, layer] };
        }
        var rate = shotRates.GetValueOrDefault(Text(hit,"event_inst_id"));
        return arrow != null && rate > 1 ? arrow with { Fraction = 1 - 1 / rate, SpendId = arrow } : null;
    }

    internal Typhoeus Fork()
    {
        var copy = (Typhoeus)MemberwiseClone();
        copy.points = new(points);
        copy.arrows = new(arrows);
        copy.fields = new(fields);
        copy.bursts = new(bursts);
        copy.forcedIds = new(forcedIds);
        copy.consumed = new(consumed);
        copy.shotRates = new(shotRates);
        copy.gains = gains.Fork();
        return copy;
    }
}
