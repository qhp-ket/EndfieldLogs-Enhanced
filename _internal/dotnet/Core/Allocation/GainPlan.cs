using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

internal readonly record struct PersonalGain(double Rate, ItemAmounts Items, double Talent);

// Keep the approved rates, not the full window list or a second allocation.
// q = multiplier of the entire zone / multiplier of the retained baseline.
internal static class GainPlan
{
    internal static ItemGain ItemFromBuff(string key) =>
        key.StartsWith("buff_wpn_", StringComparison.Ordinal) ? ItemGain.Weapon :
        key.StartsWith("buff_equipsuit_", StringComparison.Ordinal) ? ItemGain.Suit : ItemGain.None;

    internal static bool Common(string zone) => zone is "atk" or "dmg_inc" or "amp" or "fragile" or
        "vuln_taken" or "combo" or "prod_dmg_inc" or "prod_vuln_taken";

    internal static ItemGain ArtsItem(EvidenceObject entry) => Text(entry, "source_type") switch
    {
        "weapon_skill" => ItemGain.Weapon,
        "equip" => ItemGain.Equipment,
        "equip_suit" => ItemGain.Suit,
        _ => ItemGain.None
    };

    internal static bool ItemZone(string zone) => Common(zone) || zone == "arts_strength";

    private static bool IsWeaponGain(EvidenceObject entry, string zone)
    {
        var id = Text(entry, "source_id");
        if (id.StartsWith("sk_wpn_", StringComparison.Ordinal)) return true;
        if (zone == "atk") return ReviewedItemFields.BasicAttack.Contains(id);
        return zone == "dmg_inc" && id.StartsWith("wpn_sp_attr_", StringComparison.Ordinal) &&
            Text(entry, "evidence_kind") == "current_official_item_skill_card_attribute";
    }

    internal static void AddStatic(HitAllocation state, EvidenceObject entry, string zone, double rate)
    {
        if (!state.Input.TrackResources) return;
        var item = Text(entry, "source_type") switch
        {
            "weapon_skill" when IsWeaponGain(entry, zone) => ItemGain.Weapon,
            "equip" when Number(entry, "attr_index") == 3 && zone == "dmg_inc" => ItemGain.Equipment,
            "equip_suit" => ItemGain.Suit,
            _ => ItemGain.None
        };
        if (item != ItemGain.None && Common(zone)) Add(state, zone, rate, item, Text(entry, "source_id"),
            term: state.Input.ItemDetails ? ItemTerm.Static(item, entry, zone) : default);
    }

    internal static void Add(HitAllocation state, string zone, double rate, ItemGain item, string? key = null,
        ItemAmounts abilityFraction = default, ItemTerm term = default, string skill = "")
    {
        if (!state.Input.TrackResources || !(rate > 0) || !double.IsFinite(rate)) return;
        if (zone == "res") item = ItemGain.None;
        else if (!ItemZone(zone)) return;
        var gains = state.Gains ??= new(StringComparer.Ordinal);
        var previous = gains.GetValueOrDefault(zone);
        // In an independent product the additive measure is log(1 + rate).
        var weight = zone.StartsWith("prod_", StringComparison.Ordinal) ? Math.Log(1 + rate) : rate;
        if (state.Input.ItemDetails)
        {
            var origins = state.PersonalSources ??= [];
            if (!origins.TryGetValue(zone, out var terms)) origins[zone] = terms = [];
            SkillGains.Add(terms, SkillGains.Id(key ?? "", skill, zone, term), weight);
        }
        // Personal talents that spend a resource must move with their funding pool.
        var talent = (state.Attacker, key, zone) switch
        {
            (SiCombo.Actor, SiCombo.Potential, "atk") => Math.Max(0, rate - .08),
            (Minghe, PulsePotential.Key, "dmg_inc") or (DaPanTalent.Actor, DaPanTalent.Key, "dmg_inc") => rate,
            _ => 0
        };
        gains[zone] = new(previous.Rate + weight, previous.Items.Add(item, weight, term) + abilityFraction * weight, previous.Talent + talent);
    }

    // Compare the personal multiplier with the same retained denominator as the ordinary allocator.
    private static double PersonalLog(HitAllocation state, string zone, double gain)
    {
        if (zone.StartsWith("prod_", StringComparison.Ordinal)) return gain;
        var own = state.SelfByZone.GetValueOrDefault(zone);
        if (zone == "arts_strength")
        {
            var count = Math.Max(1, Number(state.Hit, "arts_strength_damage_factor_count"));
            return count * Math.Log(state.ArtsFactor(own) / state.ArtsFactor(own - gain));
        }
        var basis = zone == "res"
            ? (state.ResistanceNumerator ?? 0) - state.ExternalSums.GetValueOrDefault(zone) - gain
            : 1 + own - gain;
        return basis > 0 ? Math.Log(1 + gain / basis) : 0;
    }

    // An independent damage proc is itself an item effect. Other credited
    // multipliers and ability points have already been removed from its base.
    private static ItemAmounts BaseItems(HitAllocation state)
    {
        var items = AbilityShare(state);
        var kind = Text(state.Hit, "skill_key") switch
        {
            "buff_equipsuit_physuit_01" => ItemGain.Suit,
            "sk_wpn_lance_0010" => ItemGain.Weapon,
            _ => ItemGain.None
        };
        if (kind == ItemGain.None || items.Total >= 1) return items;
        var component = kind == ItemGain.Suit ? ItemComponent.SuitTrigger : ItemComponent.WeaponTrigger;
        var trigger = kind == ItemGain.Suit ? "buff_equipsuit_physuit_01" : "buff_wpn_lance_0010";
        return items.Add(kind, 1 - items.Total, state.Input.ItemDetails ? new(component, "extra_physical", trigger) : default);
    }

    private static ItemAmounts AbilityShare(HitAllocation state)
    {
        if (state.Attack.Kind == AttackDependence.Independent)
            return ItemAmounts.Read(state.Hit.Get("_stat_damage_items"));
        if (state.Attack.Kind is not (AttackDependence.Linear or AttackDependence.Affine) ||
            state.Hit.Get("_ability_items") is not EvidenceObject items) return default;
        if (state.Attack.Kind == AttackDependence.Linear) return ItemAmounts.Read(items);
        if (state.AttackBaselineError != null || state.FixedDamageRatio < 0) return default;
        // The log split already removed personal attack buffs. A fixed skill
        // addition left in the base cannot be attributed to ability points.
        var basis = 1 + state.SelfByZone.GetValueOrDefault("atk") - (state.Gains?.GetValueOrDefault("atk").Rate ?? 0);
        return basis > state.FixedDamageRatio ? ItemAmounts.Read(items) * (1 - state.FixedDamageRatio / basis) : default;
    }

    internal static void Capture(HitAllocation state, ContributionShares shares)
    {
        if (state.InvalidNumericAllocation || state.HitValue <= 0) return;
        var fields = (Dictionary<string, EvidenceValue>)state.Hit.Fields;
        var ability = BaseItems(state);
        if (state.Gains == null && state.Multipliers.Count == 0 && ability.Total == 0) return;
        Dictionary<string, ItemAmounts> support = new(StringComparer.Ordinal);
        var ordinaryLog = Math.Log(shares.ProductExternal);
        foreach (var (zone, multiplier) in state.Multipliers)
        {
            if (ordinaryLog <= 0 || !ItemZone(zone)) continue;
            var unit = shares.ExternalPool * Math.Log(multiplier) / ordinaryLog / state.ExternalSums[zone];
            foreach (var row in state.ExternalByZone[zone])
            {
                var credit = unit * row.Rate;
                if (row.Item != ItemGain.None || row.ItemFraction.Total > 0)
                {
                    support[row.Provider] = support.GetValueOrDefault(row.Provider).Add(row.Item, credit)
                        + row.ItemFraction * credit;
                }
            }
        }
        if (shares.Origins is { } origins) SkillGains.Capture(fields, origins);

        var own = Math.Max(0, shares.Contributions.GetValueOrDefault(state.Attacker) - Number(state.Hit, "_arts_support"));
        ItemAmounts personal = default;
        double selfLog = 0;
        List<EvidenceValue> zones = [];
        HashSet<string> included = [];
        if (state.Gains is { Count: > 0 } gains)
        {
            foreach (var (zone, gain) in gains)
            {
                if (zone == "atk" && state.AttackBaselineError != null || state.UnresolvedStackZones.Contains(zone)) continue;
                var log = PersonalLog(state, zone, gain.Rate);
                if (!double.IsFinite(log) || log <= 0) continue;
                included.Add(zone);
                selfLog += log;
                var items = gain.Items;
                if (state.ResourceEffects != null)
                    foreach (var status in state.ResourceEffects)
                        if (status.Zone == zone && status.Provider == state.Attacker)
                            items += status.RetainedItemFraction * status.Rate;
                personal += items * (log / gain.Rate);
                zones.Add(Zone(state, zone, gain, log));
            }
            if (selfLog > 0)
            {
                // Without self attribution, item gains subdivide the attacker's existing share only.
                personal *= own * (1 - Math.Exp(-selfLog)) / selfLog;
            }
        }
        // Ability points are part of the attack base, never a separate support multiplier.
        if (ability.Total > 0) personal += ability * (own * Math.Exp(-selfLog));
        // A teammate's status can have personal arts even when the attacker has no self buff.
        if (selfLog > 0 || ordinaryLog > 0 && state.ResourceEffects?.Any(status =>
            status.Arts?.Points.ContainsKey(status.Provider) == true) == true)
        {
            foreach (var zone in state.Multipliers.Keys)
                if (!included.Contains(zone)) zones.Add(Zone(state, zone, default, 0));
            var plan = BuffEvidence.Object(
                ("damage", new EvidenceReal(state.HitValue)), ("zones", new EvidenceArray(zones)),
                ("statuses", new EvidenceArray((state.ResourceEffects ?? []).Select(status => Status(state, status)).ToArray())));
            if (ability.Total > 0) ((Dictionary<string,EvidenceValue>)plan.Fields)["ability"] = ability.Export();
            fields["_gain_plan"] = plan;
        }
        ItemAttribution.Attach(fields, state.Attacker, personal, support);
    }

    private static EvidenceObject Zone(HitAllocation state, string zone, PersonalGain gain, double selfLog)
    {
        var external = state.Multipliers.GetValueOrDefault(zone, 1);
        var donors = external > 1 ? state.ExternalByZone[zone].Select(row => (EvidenceValue)new EvidenceArray([
            new EvidenceText(row.Provider), new EvidenceReal(row.Rate),
            row.ItemFraction.Total > 0 ? row.ItemFraction.Export() : new EvidenceInteger((int)row.Item)])).ToArray() : [];
        var row = BuffEvidence.Object(("zone", new EvidenceText(zone)), ("log", new EvidenceReal(selfLog + Math.Log(external))),
            ("self", new EvidenceReal(gain.Rate)), ("items", gain.Items.Total > 0 ? gain.Items.Export() : EvidenceNull.Value),
            ("donors", new EvidenceArray(donors)));
        if (state.Input.ItemDetails)
        {
            var fields = (Dictionary<string, EvidenceValue>)row.Fields;
            if (gain.Rate > 0 && state.PersonalSources?.TryGetValue(zone, out var own) == true)
                fields["own_origins"] = SkillGains.Export(own);
            if (external > 1)
                fields["donor_origins"] = new EvidenceArray(state.ExternalByZone[zone].Select(d =>
                    (EvidenceValue)new EvidenceText(d.SkillSource ?? SkillGains.Id("", "", zone))).ToArray());
        }
        if (gain.Talent > 0) ((Dictionary<string, EvidenceValue>)row.Fields)["talent"] = new EvidenceReal(gain.Talent);
        return row;
    }

    private static EvidenceObject Status(HitAllocation state, StatusCredit status) => BuffEvidence.Object(
        ("zone", new EvidenceText(status.Zone)), ("line", new EvidenceInteger(status.Line)), ("key", new EvidenceText(status.Key)),
        ("provider", new EvidenceText(status.Provider)), ("rate", new EvidenceReal(status.Rate)),
        ("full", new EvidenceReal(status.FullRate)), ("fixed", new EvidenceReal(status.FixedRate)),
        ("resources", new EvidenceBoolean(status.TrackResources)),
        ("fraction", new EvidenceReal(StatusSettlement.SelfFraction(state, status))),
        ("arts_origins", (EvidenceValue?)status.Arts?.Origins ?? EvidenceNull.Value),
        ("arts_items", status.Arts?.Items is { } items ? StatusItems.Export(items) : EvidenceNull.Value),
        ("arts", status.Arts is { } arts ? new EvidenceObject(arts.Points.ToDictionary(pair => pair.Key,
            pair => (EvidenceValue)new EvidenceReal(pair.Value))) : EvidenceNull.Value));
}
