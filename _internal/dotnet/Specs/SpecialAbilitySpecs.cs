using System.Numerics;
using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class SpecialAbilitySpecs
{
    private static EvidenceObject Obj(string json) => (EvidenceObject)EvidenceJson.Parse(json);
    private static EvidenceObject Set(EvidenceObject row, params (string Key, EvidenceValue Value)[] values)
    {
        var fields = new Dictionary<string, EvidenceValue>(row.Fields);
        foreach (var (key, value) in values) fields[key] = value;
        return new(fields);
    }
    private static bool Near(double a, double b) => Math.Abs(a-b) < 1e-7;

    private static AbilityContribution Loadout()
    {
        var armor = Obj("""
            {"attribute_source_sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
             "attribute_modifiers":[
             {"attrIndex":0,"attrType":3,"modifierType":5,"modifyAttributeType":0,"attrValues":[10]},
             {"attrIndex":1,"attrType":42,"modifierType":5,"modifyAttributeType":0,"attrValues":[20]},
             {"attrIndex":2,"attrType":41,"modifierType":5,"modifyAttributeType":0,"attrValues":[40]}]}
            """);
        var weapon = Obj("""{"weapon_skill_ids":["wpn_attr_will_high"]}""");
        var deriver = new StaticMultiplierDeriver(new Dictionary<string,EvidenceObject> { ["armor"]=armor },
            new Dictionary<string,EvidenceObject> { ["spear"]=weapon },new Dictionary<string,string>(),Obj("{}"));
        var row = deriver.Derive(Obj("""
            {"potential":1,"weapon_template":"spear","weapon_source_skills":[{"skill_id":"wpn_attr_will_high","bb":{"will":30}}],
             "equipment_snapshot_complete":true,"equips":[{"slot":0,"item_id":"armor"}]}
            """)).Loadout;
        return AbilityContribution.From(row,deriver);
    }

    internal static void Run(Action<bool,string> check, HitAllocator allocator, ReportHitInput template)
    {
        var gear = Loadout();
        var points = gear.Points(42,39,42,150,100);
        check(points == new ItemAmounts(30,20,0) && gear.EquippedDefense == 10 && gear.Potential == 1,
            "Individually verified gear carries armor, ability points and the actual potential");
        AbilityBonuses(check);
        Talents(check, template, gear);
        Independent(check, allocator, template, gear);
        Scales(check);
        Support(check, allocator, template, gear);
    }

    private static void Talents(Action<bool,string> check, ReportHitInput template, AbilityContribution gear)
    {
        var talent = Obj("""
            {"event_key":"buff_chr_0015_lifeng_talent_1","ts_ms":500,"line_no":2,
             "source_character_key":"chr_0015_lifeng","source_actor_id":"1","target_actor_id":"1","bb_values":{"atk_up":0.00100000005}}
            """);
        var actor = Set(template.Evidence,("character_key",new EvidenceText("chr_0015_lifeng")));
        var attrs = new Dictionary<BigInteger,EvidenceValue>
        {
            [39]=new EvidenceReal(100), [40]=new EvidenceReal(100), [41]=new EvidenceReal(150.5), [42]=new EvidenceReal(150.5),
            [76]=new EvidenceReal(.002), [77]=new EvidenceReal(.005), [78]=new EvidenceReal(0), [79]=new EvidenceReal(0)
        };
        var hit = template with { Evidence=actor, Attributes=attrs, BasicAttributes = new Dictionary<BigInteger,EvidenceValue>
            { [39]=new EvidenceReal(100), [40]=new EvidenceReal(100), [41]=new EvidenceReal(100.5), [42]=new EvidenceReal(100.5) } };
        EvidenceObject Resolve(params EvidenceObject[] states)
        {
            Dictionary<string,EvidenceValue> fields = [];
            AbilityContribution.Attach(hit,Obj("""{"main_attr_type":40,"sub_attr_type":39}"""),gear,fields,
                AbilityTalents.Rate(actor,states));
            return new(fields);
        }
        var applied = Resolve(talent);
        var items = ItemAmounts.Read(applied.Get("_ability_items"));
        check(Near(Number(applied,"attack_ability_factor"),2) && Near(items.Equipment*2,.06) && Near(items.Weapon*2,.03),
            "Lifeng uses the active insight talent after a zero-coefficient panel, excluding partial points");
        var disabled = Set(talent,("enable_observations",EvidenceJson.Parse("""[{"ts_ms":600,"line_no":3,"enabled":false}]""")));
        var ended = Set(talent,("end_ts_ms",new EvidenceInteger(1000)),("end_line_no",new EvidenceInteger(10)));
        check(Near(Number(Resolve(disabled),"attack_ability_factor"),1.7) &&
            Near(Number(Resolve(ended),"attack_ability_factor"),1.7) &&
            Near(Number(Resolve(Set(talent,("target_actor_id",new EvidenceText("2")))),"attack_ability_factor"),1.7) &&
            Near(Number(Resolve(Set(talent,("ts_ms",new EvidenceInteger(1200)))),"attack_ability_factor"),1.7),
            "A disabled, expired, other-actor or future talent cannot change the baseline");
        attrs[78]=attrs[79]=new EvidenceReal(.0015);
        check(Near(Number(Resolve(talent),"attack_ability_factor"),2.15) &&
            Near(Number(Resolve(),"attack_ability_factor"),2.15), "Positive observed coefficients take precedence without doubling");
        var cache = new LiveHitPreparationCache();
        cache.Begin(gear,new Dictionary<string,EvidenceObject>(),[talent]);
        cache.Begin(gear,new Dictionary<string,EvidenceObject>(),[Set(talent)]);
        cache.Begin(gear,new Dictionary<string,EvidenceObject>(),[ended]);
        check(cache.ContextChanges == 2, "Live preparation reuses equal talent evidence and invalidates a revised lifetime");
    }

    private static void Independent(Action<bool,string> check, HitAllocator allocator, ReportHitInput template, AbilityContribution gear)
    {
        var unit = Obj("""
            {"source":"current_typed_damage_unit","simpleCalculation":false,
             "atkCalculation":{"$type":"Beyond.Gameplay.Core.MultiplyAttributeCalculation","valueSource":"AttackerOrHealer",
              "attributeType":"Def","multiplier":{"useBlackboardKey":true,"blackboardKey":"def_scale"},
              "addition":{"useBlackboardKey":true,"blackboardKey":"dmg_base"}}}
            """);
        var data = Set(template.Evidence,("skill_key",new EvidenceText("buff_chr_0020_meurs_potential_1")),
            ("character_key",new EvidenceText("chr_0020_meurs")), ("hit_value",new EvidenceReal(690)), ("damage_calculation",unit));
        var attrs = new Dictionary<BigInteger,EvidenceValue>{[3]=new EvidenceReal(78), [42]=new EvidenceReal(150)};
        var hit = template with { Evidence=data, Attributes=attrs, BasicAttributes=new Dictionary<BigInteger,EvidenceValue>
            { [3]=new EvidenceReal(50), [42]=new EvidenceReal(100) } };
        var stats = Obj("""{"main_attr_type":39,"sub_attr_type":42}""");
        ItemAmounts Credit(ReportHitInput input, double rate)
        {
            var fields = new Dictionary<string,EvidenceValue>(input.Evidence.Fields);
            AbilityContribution.Attach(input,stats,gear,fields,rate);
            var ledger = new DamageShareLedger(allocator,new Dictionary<string,EvidenceObject>(),true);
            var result = ledger.Compute([input with { Evidence=new(fields) }],[],[]);
            return new ContributionSources(result.Hits,false).Total("chr_0020_meurs",690).Items.Direct;
        }
        bool Correct(ItemAmounts result) => Near(result.Weapon,18) && Near(result.Equipment,62);
        check(Correct(Credit(hit,0)) && Correct(Credit(hit,1.2)), "Meurs splits the loss of five ten-point steps and armor, leaving base damage personal");
        attrs[3]=new EvidenceReal(60);
        check(Correct(Credit(hit,1.2)) && Near(Credit(hit,0).Weapon,0), "Only active defense evidence fills a pre-passive panel");
        attrs[3]=new EvidenceReal(74);
        check(Credit(hit,1.2).Weapon == 0, "Unexplained defense cannot be converted into a Will multiplier");
        var sub = Obj("""
            {"source":"current_typed_damage_unit","simpleCalculation":false,"atkCalculation":{
             "$type":"Beyond.Gameplay.Core.PrimaryAttrCalculation","valueSource":"AttackerOrHealer",
             "type":"Sub","applyScale":true,"valueScale":{"useBlackboardKey":false,"value":0.8}}}
            """);
        var own = hit with { Evidence=Set(data,("skill_key",new EvidenceText("buff_common_fire_triggered")),("damage_calculation",sub)) };
        check(Near(Credit(own,0).Weapon,138) && Near(Credit(own,0).Equipment,92) &&
            Credit(own with { Evidence=Set(own.Evidence,("skill_key",new EvidenceText("unreviewed"))) },0).Total == 0,
            "A verified secondary-stat unit reads that stat directly, without treating other units as such");
    }
}
