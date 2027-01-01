using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void ConsumedBuffs(Action<bool,string> check)
    {
        SiAttackBonus(check);
        SiFiveLayers(check);
        DaPanDamageBonus(check);
        LastRiteVulnerability(check);
    }

    private static void SiFiveLayers(Action<bool,string> check)
    {
        const string actor = SiCombo.Actor;
        var rows = new[] {
            Row(Fire, Provider, 1, 10, uid:"1", end:30, extra:""" "end_line_no":5, """),
            Row(Fire, Provider, 2, 15), Row(Fire, Provider, 3, 20), Row(Fire, Provider, 4, 25),
            Row(SiCombo.Marker, actor, 6, 30, "3", "4", 55),
            Row(SiCombo.Potential, actor, 9, 60, "3", "6", 150, """{"potential2_count":0.23}""") };
        var signals = new[] { Row(SiCombo.Cast, actor, 7, 50, "3"),
            Row(SiCombo.Area, actor, 8, 60, "5", extra:""" "phase":"start","skill_inst_id":"77", """) };
        var ordinary = Ordinary(Hit("attack", actor, """ "_resource_attack_basis":1, """));
        var sources = new ContributionSources(ordinary.Hits, true);
        var result = ResourceAllocation.Apply(ordinary, rows, signals, sources:sources);
        var unit = 50000 * .03 / 1.23;
        check(Math.Abs(result.Totals[Provider] - 4 * unit) < 1e-6 &&
            Math.Abs(sources.Total(actor, result.Totals[actor]).Resource!.Value - unit) < 1e-6,
            "Four real layers plus P5 give Si 23% attack, with the 15% increment split 4:1");
        var finisher = Ordinary(Hit(SiCombo.Area, actor, """
            "event_owner_id":"5","action_id":93,
            "calc_bb_values":{"88":{"combolayer_count":5},"89":{"atk_scale_count":5.75},"91":{"atk_scale_count":9.775}},
            """));
        sources = new ContributionSources(finisher.Hits, true);
        result = ResourceAllocation.Apply(finisher, rows, signals, sources:sources);
        unit = 50000 / 8.5;
        check(Math.Abs(result.Totals[Provider] - 4 * unit) < 1e-6 &&
            Math.Abs(sources.Total(actor, result.Totals[actor]).Resource!.Value - unit) < 1e-6 &&
            Math.Abs(result.Totals.Values.Sum() - 128000) < 1e-6,
            "Si's P5 finisher has the same 4:1 ownership and retains the fixed coefficient");
        var partial = ResourceAllocation.Apply(finisher, [rows[0], ..rows[2..]], signals);
        check(Math.Abs(partial.Totals[Provider] - 3 * unit) < 1e-6,
            "A missing application never raises the other providers' weight");
    }

    private static void SiAttackBonus(Action<bool,string> check)
    {
        const string actor = SiCombo.Actor;
        var rows = new[] {
            Row(Fire, Provider, 1, 10, uid:"1", end:30, extra:""" "end_line_no":3, """),
            Row(Fire, Other, 2, 20),
            Row(SiCombo.Marker, actor, 4, 30, "3", "4", 55),
            Row(SiCombo.Potential, actor, 8, 60, "3", "6", 150, """{"potential2_count":0.17}""") };
        var signals = new ResourceSignals();
        signals.Observe(5, new(5, 50, "skill_cast", Obj($$"""
            {"skill":"{{SiCombo.Cast}}","phase":"start","owner_id":"3","skill_inst_id":"70"}
            """), Obj("{}")));
        signals.Observe(6, new(6, 60, "skill_cast", Obj($$"""
            {"skill":"{{SiCombo.Area}}","phase":"start","owner_id":"5","skill_inst_id":"77"}
            """), Obj("{}")));
        signals.Observe(7, new(7, 60, "blackboard_calculation", Obj($$"""
            {"skill":"{{SiCombo.Area}}","action_id":19,"key":"combolayer_count","final_value":0.17,"owner_id":"5"}
            """), Obj("{}")));
        var hit = Hit("attack", actor);
        var state = new HitAllocation(new(Ordinary(hit).Hits[0], [])) {
            Attacker = actor, Attack = new(AttackDependence.Linear, EvidenceNull.Value), SiAttackIncluded = .17 };
        state.SelfByZone["atk"] = .50;
        ResourceAllocation.RecordPersonalFactors(state);
        var ordinary = Ordinary(state.Hit);
        var sources = new ContributionSources(ordinary.Hits, true);
        var result = ResourceAllocation.Apply(ordinary, rows, signals.Snapshot(), sources:sources);
        check(Math.Abs(result.Totals[Provider] - 1000) < 1e-6 && Math.Abs(result.Totals[Other] - 1000) < 1e-6 &&
              Math.Abs(sources.Total(actor, result.Totals[actor]).Resource!.Value - 1000) < 1e-6 &&
              Math.Abs(result.Totals[actor] - 98000) < 1e-6 && result.Totals["chr_support"] == 28000,
            "Si P2 keeps 8% base and shares three equal 3% layers including her own fifth potential");
        var normal = rows[..3].Append(Row(SiCombo.Potential, actor, 8, 60, "3", "6", 150,
            """{"potential2_count":0.14}""")).ToArray();
        var regular = ResourceAllocation.Apply(ordinary, normal, signals.Snapshot().Take(2).ToArray());
        check(Math.Abs(regular.Totals[Provider] - 1500 / 1.47) < 1e-6 &&
              ResourceAllocation.Apply(ordinary, normal, signals.Snapshot()) == ordinary &&
              ResourceAllocation.Apply(Ordinary(hit), rows, signals.Snapshot()).Totals.Count == 2,
            "Si without P5 uses two real layers; conflicting rates and absent attack basis do not pay");
        var finisher = Hit(SiCombo.Area, actor, """
            "event_owner_id":"5","action_id":93,"_resource_attack_basis":1.33,
            "calc_bb_values":{"88":{"combolayer_count":3},"89":{"atk_scale_count":3},"91":{"atk_scale_count":6.5}},
            """);
        var both = ResourceAllocation.Apply(Ordinary(finisher), rows, signals.Snapshot());
        check(Math.Abs(both.Totals[Provider] - (1000 + 47000 / 6.5)) < 1e-6 &&
              Math.Abs(both.Totals.Values.Sum() - 128000) < 1e-6,
            "Si's actual attack gain and finisher increment never pay on the same portion twice");
    }

    private static void DaPanDamageBonus(Action<bool,string> check)
    {
        const string actor = DaPanTalent.Actor;
        var rows = new[] {
            Row(Guard,Provider,1,10,uid:"1",end:30), Row(Guard,Provider,2,15), Row(Guard,Other,3,20),
            Row(Crush,actor,4,30,uid:"2",bb:"""{"count":3}"""),
            Row(DaPanTalent.Key,actor,5,30,"3","3",150,"""{"dmg_up":0.06}"""),
            Row(Guard,Other,6,40,uid:"4",end:50), Row(Guard,Other,7,45),
            Row(DaPanTalent.Key,actor,8,50,"3","5",180,"""{"dmg_up":0.06}"""),
            Row(Fracture,actor,9,50,uid:"6",bb:"""{"count":2}""") };
        var state = new HitAllocation(new(Ordinary(Hit("attack",actor,""" "dpd_raw":{"atk_zones":[1,1.7]}, """)).Hits[0], []))
            { Attacker = actor, Element = "physical" };
        state.ExternalSums["dmg_inc"] = .2;
        ResourceAllocation.RecordPersonalFactors(state);
        var ordinary = Ordinary(state.Hit);
        var result = ResourceAllocation.Apply(ordinary,rows);
        check(Math.Abs(result.Totals[Provider] - 8000d / 3) < 1e-6 &&
              Math.Abs(result.Totals[Other] - 16000d / 3) < 1e-6 && result.Totals[actor] == 92000,
            "Da Pan uses four active slots and trims the older batch proportionally");
        check(ResourceAllocation.Apply(ordinary,rows[..4]) == ordinary &&
              ResourceAllocation.Apply(ordinary,[..rows[..4],Row(DaPanTalent.Key,actor,5,30,"3","3",90,
                  """{"dmg_up":0.06}""")]) == ordinary,
            "No physical damage bonus without a matching live talent buff");
    }

    private static void LastRiteVulnerability(Action<bool,string> check)
    {
        const string actor = LastRiteTalent.Actor;
        var rows = new[] {
            Row(Nature, Provider, 1, 10, uid:"1", end:40), Row(Nature, Other, 2, 20),
            Row(LastRiteTalent.Key,actor,3,40,uid:"2",end:150,bb:"""{"crystal_vul":0.08}"""),
            Row(LastRiteTalent.Child,actor,4,40,uid:"3",end:150,bb:"""{"rate":0.08}""") };
        var hit = Hit("ally");
        var fields = (Dictionary<string,EvidenceValue>)hit.Fields;
        fields["rdps_contributions"] = Obj($$"""{"chr_admin":100000,"{{actor}}":28000}""");
        fields["_resource_effects"] = new EvidenceArray([Obj(
            $$"""{"provider":"{{actor}}","line":4,"credit":20000,"rate":0.08}""")]);
        var ordinary = Ordinary(hit) with { Totals = new Dictionary<string,double> { [actor]=28000, ["chr_admin"]=100000 } };
        var result = ResourceAllocation.Apply(ordinary,rows);
        check(result.Totals[actor] == 18000 && result.Totals["chr_admin"] == 100000 &&
            result.Totals[Provider] == 5000 && result.Totals[Other] == 5000,
            "Last Rite shares only the active cold vulnerability's credit, including non-cold consumed infliction");
        var own = Hit(actor+"_ultimate_skill", actor, $$"""
            "_resource_effects":[{"provider":"{{actor}}","line":3,"rate":0.12,"fraction":0.1}],
            """);
        var boosted = ResourceAllocation.Apply(Ordinary(own),rows);
        check(Math.Abs(boosted.Totals[Provider] - 5000d / 3) < 1e-6 &&
            ResourceAllocation.Apply(ordinary,rows[2..]) == ordinary &&
            StatusEffect(LastRiteTalent.Child,"cryst",actor) && !StatusEffect(LastRiteTalent.Child,"cryst",Other),
            "Last Rite keeps the ultimate multiplier and rejects an unbound child or foreign provider");
        var state = new HitAllocation(new(Ordinary(Hit(actor+"_ultimate_skill",actor,
            """ "dpd_raw":{"def_zones":[1,1,1,1,1,1.32]}, """)).Hits[0], [])) {
            Attacker = actor, ResourceEffects = [new(3, "fragile", actor, .08, .08, true, null, LastRiteTalent.Child)] };
        state.SelfByZone["fragile"] = .08;
        state.ExternalSums["fragile"] = .20;
        StatusSettlement.Apply(state, new(1, 50000, 0, new Dictionary<string,double> { [actor] = 50000 }));
        var measured = ResourceAllocation.Apply(Ordinary(state.Hit),rows);
        check(Math.Abs(measured.Totals[Provider] - 25000 * .08 / 1.12) < 1e-6,
            "Last Rite uses the observed amplified denominator after removing unrelated external vulnerability");
    }
}
