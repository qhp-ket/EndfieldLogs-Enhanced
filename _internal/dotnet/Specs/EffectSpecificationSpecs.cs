using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;

internal static class EffectSpecificationSpecs
{
    public static void Run(Action<bool, string> check)
    {
        static EvidenceObject Obj(string json) => (EvidenceObject)EvidenceJson.Parse(json);
        var root = Obj("""
            {"damageModifier":[{"enableSide":"Attacker",
              "condition":{"onlyExecuteWhenSourceIsMainChar":false,"onlyExecuteWhenSourceIsGuard":false,"actionData":[]},
              "damageProcessors":[{"$type":"Beyond.Gameplay.Core.DamageScaleProcessor","side":"Attacker","zoneName":"NormalCalcZone",
                "addition":{"useBlackboardKey":true,"blackboardKey":"rate"}}]}],
             "attributeModifier":{"isConvertedAttribute":false,"attributeModifiers":[]}}
            """);
        var record = Obj("""{"event_key":"buff","bb_values":{"rate":0.2}}""");
        var roots = new Dictionary<string, EvidenceObject> { ["buff"] = root };
        var zones = new Dictionary<string, EvidenceObject> { ["NormalCalcZone"] = Obj("{}") };
        EffectSpecificationCatalog Catalog(EvidenceObject registry)
        {
            EffectApproval approval = new(registry, roots, new Dictionary<string, string>(), new Dictionary<string, string>());
            return new(approval, new(roots, zones, approval), new(roots));
        }
        var original = EvidenceJsonSignature.Sorted(record);
        const string talent = "buff_chr_0037_minghe_talent_2_effectbuff";
        roots[talent] = Obj("""
            {"damageModifier":[],"attributeModifier":{"isConvertedAttribute":false,"attributeModifiers":[
            {"attributeType":"PhysicalAndSpellInflictionEnhance","formulaItem":"BaseAddition","modifyAttributeType":"Specific",
            "param":{"useBlackboardKey":true,"blackboardKey":"yuanshi_add"}}]}}
            """);
        roots[MorningStar.Key] = MorningStar.Projection;
        var weapon = Obj("""
            {"event_key":"buff_wpn_pistol_0013_up","source_character_key":"chr_0006_wolfgd",
             "source_weapon_template":"wpn_pistol_0013","target_character_key":"chr_0016_laevat",
             "bb_values":{"dmg_up":0.143,"duration":20,"max_stack":1}}
            """);
        var star = Catalog(Obj("{}")).CollectStatic(weapon).Effects;
        check(star.Count == 5 && star.All(item => item.Get("rate") is EvidenceReal { Value: 0.143 } &&
            item.Get("external_rdps_allowed") is EvidenceBoolean { Value: true }),
            "Tomorrow's Star uses the observed rate for its five damage types");
        var mismatch = new EvidenceObject(new Dictionary<string,EvidenceValue>(weapon.Fields)
            { ["source_weapon_template"] = new EvidenceText("wpn_other") });
        check(Catalog(Obj("{}")).CollectStatic(mismatch).Effects.All(item =>
            item.Get("external_rdps_allowed") is not EvidenceBoolean { Value: true }),
            "A contradictory weapon identity cannot authorize a team bonus");
        var artsCatalog = Catalog(Obj("{}"));
        var team = Obj("""
            {"event_key":"buff_chr_0037_minghe_talent_2_effectbuff","source_character_key":"chr_0037_minghe",
             "target_character_key":"chr_0029_pograni","bb_values":{"yuanshi_add":45,"duration":20}}
            """);
        var wrong = new EvidenceObject(new Dictionary<string,EvidenceValue>(team.Fields)
            { ["source_character_key"] = new EvidenceText("chr_other") });
        check(artsCatalog.CollectStatic(team).Effects is [var arts] && arts.Get("rate") is EvidenceReal { Value: 45 }
            && arts.Get("external_rdps_allowed") is EvidenceBoolean { Value: true }
            && artsCatalog.CollectStatic(wrong).Effects.All(row => row.Get("external_rdps_allowed") is not EvidenceBoolean { Value: true }),
            "Only Minghe's own typed team talent authorizes external arts at the observed point value");
        var self = Catalog(Obj("{}")).CollectStatic(record);
        check(self.Effects is [var own] && own.Get("external_rdps_allowed") is EvidenceBoolean { Value: false }
            && own.Get("rdps_whitelist_keys") is EvidenceArray { Items.Count: 0 },
            "A current typed effect can enter its own baseline without authorizing external allocation");
        var registry = Obj("""
            {"verified_effects":{"buff":{"effects":[
              {"zone":"dmg_inc","element":"fire","bb_key":"rate"},
              {"zone":"dmg_inc","element":"pulse","bb_key":"rate"}]}}}
            """);
        var approved = Catalog(registry).CollectStatic(record);
        var transferred = Catalog(registry).CollectStaticOwned((EvidenceObject)EvidenceJson.Clone(record));
        check(EvidenceJsonSignature.Sorted(transferred.Record) == EvidenceJsonSignature.Sorted(approved.Record)
            && transferred.Effects.Select(EvidenceJsonSignature.Sorted).SequenceEqual(approved.Effects.Select(EvidenceJsonSignature.Sorted)),
            "Private report ownership preserves exact static scopes, typed conditions and quality evidence");
        ((Dictionary<string, EvidenceValue>)((EvidenceObject)approved.Record.Get("bb_values")).Fields)["rate"] = new EvidenceReal(.9);
        check(((EvidenceObject)record.Get("bb_values")).Get("rate") is EvidenceReal { Value: .2 },
            "The public static-effect boundary still detaches nested blackboard values from caller evidence");
        check(approved.Effects.Count == 1 && approved.Effects[0].Get("rate") is EvidenceReal { Value: 0.2 }
            && approved.Effects[0].Get("external_rdps_allowed") is EvidenceBoolean { Value: true },
            "Two approved element rows authorize one current branch once");
        var condition = (EvidenceObject)approved.Effects[0].Get("condition");
        var terms = (EvidenceArray)condition.Get("conditions");
        var union = (EvidenceObject)terms.Items[1];
        var branches = (EvidenceArray)union.Get("conditions");
        check(condition.Get("source") is EvidenceText { Value: "typed_and_whitelist" }
            && union.Get("type") is EvidenceText { Value: "any" } && branches.Items.Count == 2,
            "Approved scopes form a union intersected with the original typed condition");
        var conflict = Obj("""{"event_key":"buff","bb_values":{"rate":0.2},"rdps_live_identity_conflict":true}""");
        var rejected = Catalog(registry).CollectStatic(conflict);
        check(rejected.Effects.Count == 0 && rejected.Record.Get("rdps_unresolved_semantic_condition") is EvidenceArray
            { Items: [EvidenceText { Value: "conflicting_live_buff_identity" }] },
            "Conflicting identity rejects effects with an explicit quality reason");
        check(EvidenceJsonSignature.Sorted(record) == original && conflict.Get("rdps_unresolved_semantic_condition") is EvidenceNull,
            "Composition returns owned evidence without changing caller records");
        roots["conduct"] = Obj("""
            {"damageModifier":[
              {"enableSide":"Defender","condition":{"onlyExecuteWhenSourceIsMainChar":false,"onlyExecuteWhenSourceIsGuard":false,"actionData":[
                {"$type":"Beyond.Gameplay.Core.Conditions.CheckDamageTypeMask.Data","isEnable":true,"damageTypeMask":92}]},
               "damageProcessors":[{"$type":"Beyond.Gameplay.Core.DamageScaleProcessor","side":"Defender","zoneName":"NormalCalcZone","addition":{"useBlackboardKey":true,"blackboardKey":"rate"}}]},
              {"enableSide":"Defender","condition":{"onlyExecuteWhenSourceIsMainChar":false,"onlyExecuteWhenSourceIsGuard":false,"actionData":[
                {"$type":"Beyond.Gameplay.Core.Conditions.CheckDamageTypeMask.Data","isEnable":true,"damageTypeMask":129},
                {"$type":"Beyond.Gameplay.Core.CompareFloat.Data","isEnable":true,"compare":"Equals","valueA":{"useBlackboardKey":true,"blackboardKey":"enhanced"},"valueB":{"useBlackboardKey":false,"value":1}}]},
               "damageProcessors":[{"$type":"Beyond.Gameplay.Core.DamageScaleProcessor","side":"Defender","zoneName":"NormalCalcZone","addition":{"useBlackboardKey":true,"blackboardKey":"rate"}}]}],
             "attributeModifier":{"isConvertedAttribute":false,"attributeModifiers":[]}}
            """);
        roots["buff_common_pulse_cryst_triggered"] = roots["conduct"];
        roots["buff_common_pulse_fire_triggered"] = roots["conduct"];
        roots["buff_common_pulse_natural_triggered"] = root;
        var variants = Catalog(Obj("""
            {"verified_effects":{"buff_common_pulse_pulse_conduct_triggered_do":{
             "aliases":["buff_common_pulse_cryst_triggered"],"effects":[{"zone":"vuln_taken","element":"all","bb_key":"rate"}]}}}
            """));
        var same = Obj("""{"event_key":"buff_common_pulse_fire_triggered","bb_values":{"rate":0.2,"enhanced":1}}""");
        var different = Obj("""{"event_key":"buff_common_pulse_natural_triggered","bb_values":{"rate":0.2,"enhanced":1}}""");
        check(variants.CollectStatic(same).Effects.Count(e => e.Get("external_rdps_allowed") is EvidenceBoolean {Value:true}) == 2
            && variants.CollectStatic(different).Effects.All(e => e.Get("external_rdps_allowed") is not EvidenceBoolean {Value:true}),
            "Conduct variants share approval only for identical typed modifiers");
        var conductCatalog = Catalog(Obj("""{"verified_effects":{"conduct":{"effects":[{"zone":"vuln_taken","element":"all","bb_key":"rate"}]}}}"""));
        foreach (var flag in new[] { "1", "0", "null" })
        {
            var observedConduct = Obj("{\"event_key\":\"conduct\",\"bb_values\":{\"rate\":0.2,\"enhanced\":" + flag + "}}");
            var conductEffects = conductCatalog.CollectStatic(observedConduct).Effects;
            check(conductEffects.Count == 2, "Both exact conduct branches retain their original predicates");
            foreach (var element in new[] { "pulse", "physical", "ether", "real" })
            {
                var damage = Obj("{\"damage_element\":\"" + element + "\"}");
                var matching = conductEffects.Count(effect => EffectConditions.Failure(effect, damage) is null);
                check(matching == (element == "pulse" || flag == "1" && element is "physical" or "ether" ? 1 : 0),
                    "Conduct applies once, with observed enhancement and exact element mask: " + flag + "/" + element);
            }
        }
    }
}
