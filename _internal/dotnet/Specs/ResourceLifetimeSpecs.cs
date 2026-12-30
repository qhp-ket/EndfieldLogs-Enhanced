using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void ResourceLifetimes(Action<bool, string> check)
    {
        const string snapshot = """ "snapshot_update":true, """;
        var ledger = new ResourceProvenance();
        ledger.Observe(Row(Fire, Provider, 1, 1, uid:"4", extra:""" "raw_duration_ms":150, """));
        ledger.Observe(Row(Fire, Other, 2, 20, uid:"4", extra:snapshot));
        check(ledger.Attached("fire",100)?.Owners is [Provider] && ledger.Attached("fire",152) == null,
            "An unchanged instance cannot add layers or reset its duration");
        ledger.ClearSpell(152);
        ledger.Observe(Row(Fire, Other, 3, 200, uid:"4", extra:snapshot));
        check(ledger.SpellSnapshot == null, "An ended stack cannot be recreated from a snapshot");

        const string owner = MoltenFlame.Actor;
        foreach (var reduceFirst in new[] { true, false })
        {
            var counter = Obj($$"""
                {"line_no":{{(reduceFirst ? 5 : 6)}},"ts_ms":40,"attachment":"{{Fire}}","target_actor_id":"8",
                 "uid":"1","remaining_layers":1,"reduce_layer":1}
                """);
            var rows = new[] {
                Row(Fire, Provider, 1, 1, uid:"1", end:90, extra:""" "end_line_no":10, """),
                Row(Fire, Other, 2, 2),
                Row(MoltenFlame.Energy, owner, 3, 10, "3", bb:"""{"count":3}"""),
                Row(MoltenFlame.Passive, owner, 4, 40, "3"),
                Row(MoltenFlame.Energy, owner, reduceFirst ? 6 : 5, 40, "3"),
                Row(SiCombo.Marker, SiCombo.Actor, 7, 40, "4", "2", 150),
                Row(MoltenFlame.Full, owner, 8, 70, "3") };
            var paid = ResourceAllocation.Apply(Ordinary(Hit(MoltenFlame.Skill, owner, """ "action_id":36, """)),
                rows, [counter]);
            check(paid.Totals.GetValueOrDefault(Provider) == 12500 && !paid.Totals.ContainsKey(Other),
                "A partial absorption funds one permanent slot, before or after its corresponding energy row");
            const string finisher = SiCombo.Actor + "_combo_skill_abilityrange";
            const string calc = """ "action_id":105,"calc_bb_values":{"100":{"combolayer_count":1},"101":{"atk_scale_count":1},"103":{"atk_scale_count":5}}, """;
            var first = ResourceAllocation.Apply(Ordinary(Hit(finisher,SiCombo.Actor,calc)),rows,[counter]).Totals;
            var second = ResourceAllocation.Apply(Ordinary(Hit(finisher,SiCombo.Actor,calc)),
                [.. rows, Row(SiCombo.Marker, SiCombo.Actor, 11, 90, "4", "3", 150)], [counter]).Totals;
            check(first.GetValueOrDefault(Provider) == 10000 && !first.ContainsKey(Other) &&
                second.GetValueOrDefault(Other) == 10000 && !second.ContainsKey(Provider),
                "Si retains only the removed batch and later inherits only what remained");
        }

        var potential = new PulsePotential();
        potential.Register(1, new([Provider]));
        potential.Observe(Row(PulsePotential.Key, Minghe, 1, 1, "2", "1", 40, """{"adddamage":0.06}"""));
        potential.Register(20, new([Other]));
        potential.Observe(Row(PulsePotential.Key, Minghe, 2, 20, "2", "2", 200, """{"adddamage":0.06}"""));
        potential.Observe(Row(PulsePotential.Key, Minghe, 3, 30, "2", "2", 300, """{"adddamage":0.06}""", snapshot));
        var bonus = potential.Bonus(Hit("attack", Minghe, """ "_resource_damage_factor":1.2, """));
        check(bonus?.Source.Weights?[Other] == 1 && Math.Abs(bonus.Value.Fraction - .05) < 1e-9,
            "A second potential instance cannot renew the expired one or count its own snapshot twice");

        var arrows = new Typhoeus();
        var target = new ResourceProvenance();
        arrows.Observe(Row(Typhoeus.Ammo, Typhoeus.Actor, 1, 1, "3", bb:"""{"count":1}"""), target);
        arrows.Observe(Row(Typhoeus.Energy, Typhoeus.Actor, 2, 2, "3", bb:"""{"count":6}"""), target);
        arrows.Observe(Row(Typhoeus.Energy, Typhoeus.Actor, 3, 3, "3", bb:"""{"count":7}"""), target);
        arrows.Observe(Row(Typhoeus.Energy, Typhoeus.Actor, 4, 4, "3", extra:snapshot), target);
        target.Observe(Row(Nature, Provider, 5, 5, uid:"1", end:10));
        arrows.Observe(Row(Typhoeus.Burst, Other, 6, 10), target);
        arrows.Observe(Row(Typhoeus.Combo, Typhoeus.Actor, 7, 20, "3"), target);
        arrows.Observe(Row(Typhoeus.ShotRate, Typhoeus.Actor, 8, 30, "77", extra:""" "value":2, """), target);
        var shot = Hit(Typhoeus.Shot, Typhoeus.Actor, """ "action_id":24, """);
        var old = arrows.Direct(shot);
        var next = arrows.Direct(shot);
        check(old?.Owners is [Typhoeus.Actor] && next?.Weights?[Provider] == .125 && next.Fraction == .5,
            "A reload preserves unused arrows. Cumulative counts and snapshots do not fill the eighth point twice");
        arrows.Direct(shot);
        var ammo = Row(Typhoeus.Ammo, Typhoeus.Actor, 9, 101, "3", "42", 109, extra:""" "snapshot_update":true,"end_line_no":11, """);
        arrows.Observe(ammo, target);
        arrows.Observe(Row(Typhoeus.Volley, Typhoeus.Actor, 10, 105, "3"), target);
        arrows.End(ammo);
        arrows.Observe(Row(Typhoeus.ShotRate, Typhoeus.Actor, 12, 110, "77", extra:""" "value":2, """), target);
        ((Dictionary<string,EvidenceValue>)shot.Fields)["ts_ms"] = new EvidenceInteger(111);
        check(arrows.Direct(shot)?.Weights?[Provider] == .125 && arrows.Direct(shot) == null,
            "The last arrow can settle once after removal at launch");

        var energy = Row(Typhoeus.Energy, Typhoeus.Actor, 14, 120, "3", "44", 150,
            """{"count":6}""", """ "end_line_no":15, """);
        arrows.Observe(energy, target);
        arrows.End(energy);
        arrows.Observe(Row(Typhoeus.Combo, Typhoeus.Actor, 16, 200, "3"), target);
        var field = Hit(Typhoeus.Actor + "_combo_persistentdamage", Typhoeus.Actor);
        check(arrows.Direct(field) == null, "An earlier hit cannot use a future combo");
        ((Dictionary<string,EvidenceValue>)field.Fields)["ts_ms"] = new EvidenceInteger(201);
        var reset = arrows.Direct(field);
        check(reset?.Weights?.Count == 0, "Expired or explicitly reset inspiration never funds the next combo");
        ArrowRemovals(check);
    }

    private static void ArrowRemovals(Action<bool,string> check)
    {
        const string actor = Typhoeus.Actor, sweetpie = "chr_0040_sweetpie";
        EvidenceObject Removal(string skill,int action) => Obj($$$"""
            {"template":"{{{Typhoeus.Ammo}}}","buff_inst_id":"51",
             "origin":{"template_str_id":"{{{skill}}}","action_id":{{{action}}},"finish_layer_cnt":1}}
            """);
        var signals = new ResourceSignals();
        signals.Observe(5,new(5,50,"buff_end",Removal(actor + "_floating_attack3",303),Obj("{}")));
        var spend = signals.Snapshot().Single();
        check(Text(spend,"event_key")==Typhoeus.AmmoUse &&
              Typhoeus.Removal(Removal(actor+"_floating_attack5",303)) == null &&
              Typhoeus.Removal(Removal("buff_"+actor+"_passive_arrowrecover",24))==Typhoeus.AmmoReset,
            "Only the paid air attack spends one arrow. A reset with the same layer count clears all");
        var stock = new Typhoeus();
        var target = new ResourceProvenance();
        var ammo = Row(Typhoeus.Ammo,actor,2,20,"3","51",50,"""{"count":3}""",""" "end_line_no":5, """);
        stock.Observe(ammo,target);
        stock.Observe(Row(Typhoeus.Volley,actor,4,40,"3"),target);
        stock.Observe(spend,target);
        stock.End(ammo);
        stock.Observe(Row(Typhoeus.ShotRate,actor,6,60,"77",extra:""" "value":2, """),target);
        var hit = Hit(Typhoeus.Shot,actor,""" "action_id":24, """);
        check(stock.Direct(hit) != null && stock.Direct(hit) != null && stock.Direct(hit) != null && stock.Direct(hit) == null,
            "A one-layer removal followed by a hit consumes one arrow and leaves the remaining two usable");
        target.Observe(Row(Nature,Provider,7,70,uid:"61",end:80));
        stock.Observe(Row(Typhoeus.Burst,sweetpie,8,80,extra:""" "source_skill_key":"chr_0040_sweetpie_combo_skill_projhit", """),target);
        stock.Observe(Row(Typhoeus.Combo,actor,9,90,"3"),target);
        var source = stock.Direct(Hit(actor+"_combo_persistentdamage",actor));
        check(source?.Weights?.GetValueOrDefault(sweetpie) == .125 && target.Attached("natural",80)?.Owners is [Provider],
            "Sweetpie forces a fresh burst. Same-tick natural attachments remain available to their actual consumer");
    }
}
