using System.Numerics;
using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;

internal static class AbilityContributionSpecs
{
    private static EvidenceObject Obj(string text) => (EvidenceObject)EvidenceJson.Parse(text);
    public static void Run(Action<bool,string> check, HitAllocator allocator, ReportHitInput template)
    {
        // Main Will and secondary Agi. The weapon grants 20 main points. Equipment
        // grants 30 Will, 10 secondary points, +20% main and +10% secondary.
        var weapon = Obj("""{"weapon_skill_ids":["wpn_attr_main_high"]}""");
        var equipment = Obj("""
            {"attribute_source_sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
             "attribute_modifiers":[
             {"attrIndex":0,"attrType":42,"modifierType":5,"modifyAttributeType":0,"attrValues":[30]},
             {"attrIndex":1,"attrType":0,"modifierType":5,"modifyAttributeType":2,"attrValues":[10]},
             {"attrIndex":2,"attrType":0,"modifierType":6,"modifyAttributeType":1,"attrValues":[0.1,0.2]},
             {"attrIndex":3,"attrType":0,"modifierType":6,"modifyAttributeType":2,"attrValues":[0.1]}]}
            """);
        var deriver = new StaticMultiplierDeriver(new Dictionary<string,EvidenceObject> { ["piece"]=equipment },
            new Dictionary<string,EvidenceObject> { ["weapon"]=weapon },new Dictionary<string,string>(), Obj("{}"));
        var row = deriver.Derive(Obj("""
            {"weapon_template":"weapon","weapon_source_skills":[{"skill_id":"wpn_attr_main_high","bb":{"mainattr":20}}],
             "equipment_snapshot_complete":true,"equips":[{"slot":0,"item_id":"piece","enhance_levels":[{"index":2,"level":1}]}]}
            """)).Loadout;
        var items = AbilityContribution.From(row,deriver);
        var stats = Obj("""{"main_attr_type":42,"sub_attr_type":40}""");
        var raw = items.Points(42,42,40,180.6,100.5);
        check(Math.Abs(raw.Equipment-60.1)<1e-8 && raw.Weapon==20 &&
            items.Points(42,42,40,180.6,100.5,whole:true).Equipment==60,
            "Status formulas retain fractional percentage points that attack conversion discards");
        var attrs = new Dictionary<BigInteger,EvidenceValue> {
            [42]=new EvidenceReal(180.6), [40]=new EvidenceReal(110.55), [76]=new EvidenceReal(0),
            [77]=new EvidenceReal(.002), [78]=new EvidenceReal(0), [79]=new EvidenceReal(.005) };
        var basic = new Dictionary<BigInteger,EvidenceValue> { [42]=new EvidenceReal(100.5), [40]=new EvidenceReal(90.5) };
        var hit = template with { Attributes = attrs, BasicAttributes = basic };
        var fields = new Dictionary<string,EvidenceValue>(Obj("""
            {"character_key":"chr_test","ts_ms":1000,"line_no":10,"target_enemy_key":"enemy","hit_value":212}
            """).Fields);
        AbilityContribution.Attach(hit,stats,items,fields);
        var parts = ItemAmounts.Read(fields["_ability_items"]);
        static bool Near(double a,double b) => Math.Abs(a-b)<1e-8;
        check(Near(((EvidenceReal)fields["attack_ability_factor"]).Value,2.12)
            && Near(parts.Weapon*212,10) && Near(parts.Equipment*212,34),
            "Primary and secondary coefficients follow the actual ability types; percentages apply after flat stats");
        var ledger = new DamageShareLedger(allocator,new Dictionary<string,EvidenceObject>(),true);
        ItemAmounts Credit() {
            var report = ledger.Compute([hit with { Evidence = new(new Dictionary<string,EvidenceValue>(fields)) }],[],[]);
            return new ContributionSources(report.Hits,false).Total("chr_test",212).Items.Direct;
        }
        check(Near(Credit().Total,44), "Ability scaling subdivides only the attack-dependent part of a hit");
        fields["damage_calculation"]=Obj("""
            {"source":"current_typed_damage_unit","simpleCalculation":false,
             "atkCalculation":{"$type":"Beyond.Gameplay.Core.PrimaryAttrCalculation"}}
            """);
        check(Credit().Total==0, "A skill reading a primary attribute directly does not inherit the attack conversion");
        fields["damage_calculation"]=Obj("""
            {"source":"current_typed_damage_unit","simpleCalculation":false,
             "atkCalculation":{"$type":"Beyond.Gameplay.Core.MultiplyAttributeCalculation","attributeType":"Atk",
              "valueSource":"AttackerOrHealer","multiplier":{"useBlackboardKey":false,"value":1},
              "addition":{"useBlackboardKey":false,"value":212}}}
            """);
        fields["base_attack_for_percent"]=new EvidenceReal(100);
        check(Near(Credit().Total,22), "Fixed skill damage is excluded when only half the hit scales with attack");
        fields.Clear();
        attrs.Remove(77);
        AbilityContribution.Attach(hit,stats,items,fields);
        check(fields.Count==0,"An absent Agi coefficient cannot be replaced by the Wisd or Will coefficient");
        attrs[77]=new EvidenceReal(.002);
        attrs[42]=new EvidenceReal(151);
        AbilityContribution.Attach(hit,stats,items,fields);
        check(Near(ItemAmounts.Read(fields["_ability_items"]).Equipment*(1+.005*151+.002*110),.19),
            "An unconfirmed main percentage is excluded while proven flat and secondary bonuses remain");
    }
}
