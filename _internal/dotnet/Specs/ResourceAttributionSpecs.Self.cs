using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void SelfBuffs(Action<bool,string> check)
    {
        const string actor = "chr_admin", ally = "chr_ally", third = "chr_third", chen = "chr_0005_chen";
        static bool Near(double value, double expected) => Math.Abs(value - expected) < 1e-7;
        var row = Ordinary(Hit(Crush)).Hits[0];
        WeaponGains(row, check);
        var state = new HitAllocation(new(row, []) { TrackResources = true, ItemDetails = true }) { Attacker = actor, HitValue = 39000 };
        state.SelfByZone["dmg_inc"] = 1.5;
        GainPlan.AddStatic(state, Obj("""{"source_type":"weapon_skill","source_id":"sk_wpn_test"}"""), "dmg_inc", 1);
        GainPlan.AddStatic(state, Obj("""{"source_type":"equip","attr_index":3}"""), "dmg_inc", .5);
        GainPlan.AddStatic(state, Obj("""{"source_type":"weapon_skill","source_id":"wpn_sp_attr_other"}"""), "dmg_inc", .2);
        GainPlan.AddStatic(state, Obj("""{"source_type":"equip","attr_index":2}"""), "dmg_inc", .2);
        GainPlan.Add(state, "crit", .2, ItemGain.Weapon);
        state.ExternalByZone["dmg_inc"] = [new(ally, .5, null) { Item = ItemGain.Suit }];
        state.ExternalByZone["fragile"] = [new(third, .3, null)];
        AllocationMultipliers.Compute(state);
        var shares = LogMarginalAllocation.Allocate(state);
        GainPlan.Capture(state, shares);
        ((Dictionary<string,EvidenceValue>)state.Hit.Fields)["rdps_contributions"] =
            new EvidenceObject(shares.Contributions.ToDictionary(x => x.Key, x => (EvidenceValue)new EvidenceReal(x.Value)));
        var ordinary = new DamageShareResult([row with { Evidence = state.Hit }], [], shares.Contributions, Obj("{}"));
        var sources = new ContributionSources(ordinary.Hits, false);
        var personal = sources.Total(actor, shares.AttackerShare);
        check(Near(personal.Attacker, 25000) && Near(personal.Items.Direct.Weapon, 10000) &&
            Near(personal.Items.Direct.Equipment, 5000) && personal.Items.Support.Total == 0 &&
            Near(sources.Total(ally, ordinary.Totals[ally]).Items.Support.Suit, ordinary.Totals[ally]),
            "Only weapon skill, third equipment bonus and suit subdivide existing credits");
        var records = Enumerable.Range(1, 4).Select(i => Buff(Guard, chen, i, i == 1 ? "1" : "")).ToList();
        records.Add(Buff(Crush, actor, 6, "77", 110, """{"count":4}"""));
        var evidence = new ResourceEvidence(ordinary, sources, records, []);
        var pool = 29000 * Math.Log(3) / Math.Log(3.9);
        foreach (var view in AttributionView.Alternatives)
        {
            var result = evidence.Calculate(new() { Views = view });
            var part = result.Sources.Total(actor, result.Totals[actor]);
            var p = view.UsesSupport() ? .5 : 1;
            var self = view.UsesSelf() ? pool * .75 : 0;
            var direct = (view.UsesSelf() ? 10000 : 25000) * p + 39000 * (1 - p);
            var kept = view.UsesResources() ? .5 : 1;
            check(Near(result.Totals.Values.Sum(), 39000) && Near(part.Attacker, direct * kept) &&
                Near(part.Support, self * p) && Near(result.Totals.GetValueOrDefault(chen), direct * (1 - kept)) &&
                Near(part.Items.Direct.Total, kept * (view.UsesSelf() ? self * (1-p) : 15000)) &&
                Near(part.Items.Support.Weapon, self * p * 2/3) &&
                Near(result.Sources.Hit(0, actor, actor, result.Totals[actor]).Items.Direct.Total, part.Items.Direct.Total),
                $"Conservation, ownership and item subsets for {view}");
            check(Near(part.Items.Direct.Terms.Sum(x => x.Value),part.Items.Direct.Total) &&
                Near(part.Items.Support.Terms.Sum(x => x.Value),part.Items.Support.Total) &&
                Near(result.Sources.Hit(0,actor,actor,result.Totals[actor]).Items.Support.Terms.Sum(x => x.Value),part.Items.Support.Total),
                $"Per-term effects follow direct retention, resource transfer and self multipliers for {view}");
            if (view.UsesSelf())
                check(Near(result.Totals[ally], pool * .25 * p) && Near(result.Totals[third], (29000 - pool) * p),
                    $"Full zone log allocation before actor assignment for {view}");
        }
        check(Near(sources.Total(actor, ordinary.Totals[actor]).Items.Direct.Total, 15000),
            "Alternate item breakdowns leave shared ordinary sources immutable");
    }

    private static void WeaponGains(ReportHitInput row, Action<bool,string> check)
    {
        var baselines = new AllocationBaselines(new(name => name));
        HitAllocation State(string json) => new(new(row with { Evidence = Obj(json) }, []) { TrackResources = true })
            { Element = "physical", School = "physical" };
        var bonuses = State("""
            {"static_multiplier_entries":[
              {"source_type":"weapon_skill","source_id":"wpn_sp_attr_atk_high","zone":"atk","rate":0.39,"attr_type":2},
              {"source_type":"weapon_skill","source_id":"wpn_sp_attr_phydam_mid","evidence_kind":"current_official_item_skill_card_attribute",
               "attr_type":50,"zone":"dmg_inc","element":"physical","rate":0.34}],
             "damage_element":"physical","damage_school":"physical","damage_decorate_mask":256}
            """);
        baselines.AttachObserved(bonuses);
        check(bonuses.Gains?["atk"].Items.Weapon == .39 && bonuses.Gains?["dmg_inc"].Items.Weapon == .34 &&
            !bonuses.Gains["atk"].Items.Terms.Any() && !bonuses.Gains["dmg_inc"].Items.Terms.Any(),
            "Weapon attack and matching damage cards are included outside the signature trait");

        foreach (var final in new[] { .6, .2 })
        {
            var observed = State("""
                {"baseline":{"50":0.6},"static_multiplier_entries":[
                 {"source_type":"weapon_skill","source_id":"wpn_sp_attr_phydam_mid","evidence_kind":"current_official_item_skill_card_attribute",
                  "attr_type":50,"zone":"dmg_inc","element":"physical","rate":0.34}],
                 "damage_element":"physical","damage_school":"physical","damage_decorate_mask":256}
                """.Replace("0.6", final == .6 ? "0.6" : "0.2"));
            baselines.AttachObserved(observed);
            check(observed.SelfByZone.GetValueOrDefault("dmg_inc") == final &&
                (observed.Gains?.GetValueOrDefault("dmg_inc").Items.Weapon ?? 0) == (final == .6 ? .34 : 0),
                "Observed damage retains its original basis and only admits covered item gains");
        }
        var flat = State("""
            {"static_flat_attack":80,"base_attack_for_percent":1000,"static_flat_attack_entries":[
              {"source_type":"weapon_skill","source_id":"sk_wpn_lance_0009","value":50},{"source_type":"equip","value":30}]}
            """);
        baselines.ResolveAttack(flat);
        check(flat.SelfByZone["atk"] == .08 && flat.Gains?["atk"].Items.Weapon == .05,
            "Only weapon flat attack is labeled, normalized once against the proper attack basis");
    }
}
