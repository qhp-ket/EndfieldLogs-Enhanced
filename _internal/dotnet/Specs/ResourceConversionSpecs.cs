using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private const string Fire = "buff_common_energy_shard_attached_fire", Pulse = "buff_common_energy_shard_attached_pulse",
        Nature = "buff_common_energy_shard_attached_natural", Provider = "chr_provider", Other = "chr_other";

    private static EvidenceObject Row(string key, string actor, int line, int time, string target = "8", string uid = "",
        int end = 0, string bb = "{}", string extra = "") => Obj($$"""
        {"event_key":"{{key}}","source_character_key":"{{actor}}","target_actor_id":"{{target}}","uid":"{{uid}}",
         "ts_ms":{{time}},"line_no":{{line}},"end_ts_ms":{{end}},{{extra}}"bb_values":{{bb}}}
        """);

    private static void ConversionChains(Action<bool,string> check)
    {
        var lightning = new[] {
            Row(Pulse,Provider,1,10,uid:"1",end:40),
            Row(Pulse,Other,2,20),
            Row(Pulse,Provider,3,30),
            Row(PulsePotential.Key,Minghe,4,40,"2","22",200,"""{"adddamage":0.06}"""),
            Row(Conduct,Minghe,5,40,uid:"8",end:900,bb:"""{"count":4,"duration":30}"""),
            Row(Thunder,Minghe,6,40,uid:"9",end:100),
            Row(Pulse,"chr_later",7,60,uid:"11",end:150),
            Row(Crush,"chr_trigger",8,100,uid:"10") };
        var detonation = Ordinary(Hit(Explosion,Minghe,""" "dynamic_bb_values":{"7":3.3,"8":13.2}, """));
        var meter = new EndfieldLogs.Core.Allocation.ContributionSources(detonation.Hits, true);
        var thunder = ResourceAllocation.Apply(detonation,lightning, sources: meter);
        check(Units(meter, thunder, Minghe, Explosion) == 1.75 && Units(meter, thunder, Provider, Explosion) == 1.5 &&
            Units(meter, thunder, Other, Explosion) == .75, "Four thunder units reserve Minghe's independent layer before conversion");
        CheckResourceFork(check, detonation, lightning, 7, 45);
        check(thunder.Totals[Minghe] == 71875 && thunder.Totals[Provider] == 18750 && thunder.Totals[Other] == 9375
            && thunder.Totals.Count == 4, "Stored pulse identities survive conduction and thunder; neither trigger nor later layers participate");
        var bonus = ResourceAllocation.Apply(Ordinary(Hit("attack",Minghe,""" "_resource_damage_factor":1.2, """)),lightning);
        check(Math.Abs(bonus.Totals[Provider]-5000d/3)<1e-6 && Math.Abs(bonus.Totals[Other]-2500d/3)<1e-6 &&
            bonus.Totals["chr_support"]==28000, "Potential 3 retains the batch mix even when only one buff is observed first");
        var natural = ResourceAllocation.Apply(Ordinary(Hit(Explosion,Minghe,""" "dynamic_bb_values":{"7":3.3,"8":3.3}, """)),
            [Row(Fire,Provider,1,10,uid:"1",end:40), Row("buff_common_pulse_cryst_triggered",Minghe,5,40,uid:"8",end:900,
                bb:"""{"count":1,"consumed_layer":1}"""),lightning[5],lightning[7]]);
        check(natural.Totals[Provider]==25000 && natural.Totals[Minghe]==75000,
            "Ordinary conduction includes the final trigger once in the downstream thunder");
        var noConverter = ResourceAllocation.Apply(detonation, lightning, weights: new(true, false));
        check(noConverter.Totals[Provider] == 25000 && noConverter.Totals[Other] == 12500 && noConverter.Totals[Minghe] == 62500,
            "Disabling the converter vote preserves Minghe's native level and all three consumed layers");
        foreach (var enabled in new[]{false,true})
        {
            ResourceProvenance ledger = new(new(true,enabled));
            foreach (var row in lightning.Take(5)) ledger.Observe(row);
            var conduct = ledger.Conduction!.Value;
            check(conduct.Rank == 4 && conduct.Source.Shares().ToDictionary()[Minghe] == (enabled ? 7d/16 : 1d/4)
                && ledger.PulseConsumption!.Value.Layers.Owners.Length == 3,
                "Downstream resources inherit the extra vote independently of rank and actual consumption");
        }
        var alias = new ResourceProvenance(new(false,true));
        alias.Observe(Row(Fire,Provider,1,10,uid:"44",end:40));
        alias.Observe(Row(Conduct,Qingting.Actor,2,40,end:100,bb:"""{"count":1}""",
            extra:""" "raw_event_key":"buff_common_pulse_cryst_triggered", """));
        check(alias.Conduction!.Value.Source.Shares().Single().Key == Provider,
            "A canonical status alias retains the ordinary reaction path even on a converter character");
        var noTrigger = ResourceAllocation.Apply(detonation, lightning, weights: new(false, true));
        check(noTrigger.Totals[Provider]==18750 && noTrigger.Totals[Minghe]==71875,
            "The ordinary reaction switch cannot affect forced conduction");

        var frozen = new[] { Row(Fire,Provider,1,10,uid:"2",end:40),
            Row("buff_common_cryst_fire_triggered",Other,2,40,uid:"3",end:100),
            Row(Shatter,"chr_admin",3,100,uid:"77",end:110) };
        var shatter = ResourceAllocation.Apply(Ordinary(Hit(Shatter)),frozen);
        check(shatter.Totals[Provider]==25000 && shatter.Totals[Other]==25000 && shatter.Totals["chr_admin"]==50000,
            "Freeze includes the trigger in the resource pool; only shatter pays it out");
        var original = ResourceAllocation.Apply(Ordinary(Hit(Shatter)),frozen,weights: new(false,true));
        check(original.Totals[Provider]==50000 && !original.Totals.ContainsKey(Other), "Disabling the trigger retains original layers only");
        var ownHit = Ordinary(Hit("buff_common_cryst_fire_triggered",Other));
        var initial = new[] {frozen[0],Row("buff_common_cryst_fire_triggered",Other,2,40,uid:"77",end:150)};
        check(ResourceAllocation.Apply(ownHit,initial).Totals[Provider]==50000 &&
            ResourceAllocation.Apply(ownHit,initial,weights:new(false,false)).Totals[Provider]==50000,
            "Conversion weights do not dilute the reaction's own damage");
        foreach (var rank in new[]{1,2})
        {
            var forced = new[] {Row(Pulse,Provider,1,10,uid:"1",end:40),
                Row(Conduct,Qingting.Actor,2,40,uid:"2",end:100,bb:$$"""{"count":{{rank}}}""")};
            foreach (var include in new[]{false,true})
            {
                ResourceProvenance tracker = new(new(!include,include));
                foreach (var row in forced) tracker.Observe(row);
                var status = tracker.Conduction!.Value;
                var shares = status.Source.Shares().ToDictionary();
                check(status.Rank==rank && shares[Provider]==(include ? .5 : 1) &&
                    shares.GetValueOrDefault(Qingting.Actor)==(include ? .5 : 0),
                    "Zhuang Fangyi receives one optional skill vote regardless of rank");
            }
        }

        var frozenHit = ResourceAllocation.Apply(Ordinary(Hit(Frozen)), [frozen[0],
            Row("buff_common_cryst_fire_triggered",Other,2,40,uid:"3",end:45),
            Row(Frozen,Other,3,40,uid:"77",end:100), Row(Shatter,"chr_admin",4,100,uid:"80")]);
        check(frozenHit.Totals[Provider]==25000 && frozenHit.Totals[Other]==25000, "Shatter inherits through the freeze instance after its initial helper expired");

        var flame = new[] { Row(Fire,Provider,1,10,uid:"1",end:40), Row(Fire,Provider,2,20),
            Row(Fire,Other,3,30), Row(MoltenFlame.Absorb,MoltenFlame.Actor,4,40),
            Row(MoltenFlame.Energy,MoltenFlame.Actor,5,40,"3",bb:"""{"count":3}"""),
            Row(MoltenFlame.Energy,MoltenFlame.Actor,6,45,"3"), Row(MoltenFlame.Full,MoltenFlame.Actor,7,70,"3"),
            Row(MoltenFlame.Burn,MoltenFlame.Actor,8,90,uid:"77",end:200) };
        var slash = Ordinary(Hit(MoltenFlame.Skill,MoltenFlame.Actor,""" "action_id":36, """));
        CheckResourceFork(check, slash, flame, 6, 40);
        var plus = ResourceAllocation.Apply(slash,flame);
        var burn = ResourceAllocation.Apply(Ordinary(Hit(MoltenFlame.Burn,MoltenFlame.Actor)),flame);
        check(plus.Totals[Provider]==25000 && plus.Totals[Other]==12500 && burn.Totals[Provider]==25000,
            "Empowered slash and forced burn inherit molten layers");
        check(ResourceAllocation.Apply(Ordinary(Hit(MoltenFlame.Skill,MoltenFlame.Actor)),flame).Totals.Count==2,
            "An ordinary Laevatain attack retains its baseline");
        // Real forced burns create a second buff. Its hit references the child only.
        var parent = flame[..^1].Append(Row(MoltenFlame.Burn, MoltenFlame.Actor, 8, 90, uid:"76", end:200)).ToArray();
        var periodic = Ordinary(Hit(MoltenFlame.Burning, MoltenFlame.Actor));
        double PeriodicCredit(string parentId, string target, int action)
        {
            var signals = new ResourceSignals();
            signals.Observe(9, new(9, 90, "buff_apply", Obj($$"""
                {"template":"buff_common_burning_status","buff_inst_id":"77","target_id":"{{target}}",
                 "origin":{"environment_type":"Buff","environment_inst_id":"{{parentId}}","action_id":{{action}} } }
                """), Obj("{}")));
            var result = ResourceAllocation.Apply(periodic, parent, signals.Snapshot());
            return result.Totals.GetValueOrDefault(Provider);
        }
        check(PeriodicCredit("76","8",3) == 25000, "A periodic burn inherits the exact forced burn's molten batch");
        check(PeriodicCredit("75","8",3) == 0 && PeriodicCredit("76","9",3) == 0 &&
            PeriodicCredit("76","8",2) == 0 && ResourceAllocation.Apply(periodic, flame).Totals.Count == 2,
            "Timing, target or reused instance alone cannot identify a forced burn");
        PassiveFlameChain(check);
        MoltenCasts(check);
        ConsumptionOrder(check);
        SiChain(check);
        ArrowChain(check);
        SwordChain(check);
        QingtingChain(check);
    }

    private static void SiChain(Action<bool,string> check)
    {
        const string finisher = SiCombo.Actor + "_combo_skill_abilityrange";
        const string calc = """ "action_id":105,"calc_bb_values":{"100":{"combolayer_count":2},"101":{"atk_scale_count":2},"103":{"atk_scale_count":5.5}}, """;
        var rows = new[] { Row(Fire,Provider,1,10,uid:"1",end:40,extra:""" "end_line_no":3, """), Row(Fire,SiCombo.Actor,2,20),
            Row(SiCombo.Marker,SiCombo.Actor,4,40,"3","2",150),
            Row(Fire,Other,5,40,uid:"4",end:130),
            Row(SiCombo.Actor+"_combo_skill",SiCombo.Actor,6,60,"3") };
        var fin = Hit(finisher,SiCombo.Actor,calc);
        var result = ResourceAllocation.Apply(Ordinary(fin),rows[..4],rows[4..]);
        var ambiguous = ResourceAllocation.Apply(Ordinary(fin),[rows[0],rows[1],
            Row(Fire,Other,1,10,"9","40",40,extra:""" "end_line_no":3, """),
            Row(Fire,Other,2,20,"9"),rows[2]],rows[4..]);
        check(ambiguous.Totals.Count==2,"Two indistinguishable simultaneous consumption candidates never assign arbitrary ownership");
        check(Math.Abs(result.Totals[Provider]-50000d/5.5)<1e-6 && !result.Totals.ContainsKey(Other),
            "Si snapshots consumed layers at the marker before the target receives new fire");
        foreach (var trigger in new[] { MoltenFlame.Passive, MoltenFlame.Absorb, "buff_common_natural_fire_triggered" })
        {
            var enemy = trigger == MoltenFlame.Passive ? "7" : "8";
            var transferred = ResourceAllocation.Apply(Ordinary(fin), [
                Row(Fire, Provider, 1, 10, uid: "1", end: 40, extra: """ "end_line_no":4, """),
                Row(Fire, Provider, 2, 15),
                Row(trigger, trigger == MoltenFlame.Absorb || trigger == MoltenFlame.Passive ? MoltenFlame.Actor : Other,
                    3, 40, enemy, uid: "4", bb: """{"consumed_layer":2}"""),
                Row(SiCombo.Marker, SiCombo.Actor, 5, 40, "3", "2", 150), Row(Fire, Other, 6, 40, uid:"5", end:130)
            ], [Row(SiCombo.Actor + "_combo_skill", SiCombo.Actor, 7, 60, "3")]);
            check(Math.Abs(transferred.Totals.GetValueOrDefault(Provider) - 100000d / 5.5) < 1e-6 &&
                !transferred.Totals.ContainsKey(Other), "Si inherits a batch consumed or absorbed before its end line: " + trigger);
        }
        var special = new SpecialResources();
        var book = new ResourceProvenance();
        foreach (var row in rows)
        {
            if (Text(row,"event_key")==SiCombo.Marker) special.Detach(rows[0],book);
            special.Observe(row,book);
            book.Observe(row);
            special.After(row,book);
        }
        check(special.Direct(Hit(finisher,SiCombo.Actor,""" "action_id":79, """)) == null && special.Direct(fin) != null,
            "Only the finisher spends Si's bonus");
        check(special.Direct(fin) != null, "One finisher can pay each of its actual targets");
        var later = Hit(finisher,SiCombo.Actor,calc);
        ((Dictionary<string,EvidenceValue>)later.Fields)["event_inst_id"] = new EvidenceText("88");
        check(special.Direct(later)==null, "A second cast cannot spend the old marker even before its buff ends");
        SiDragonSnapshot(check);
    }

    private static void SiDragonSnapshot(Action<bool,string> check)
    {
        var combo = new SiCombo();
        var signal = new ResourceSignals();
        combo.Spent("8", 10, new([Provider,Provider]));
        combo.Observe(Row(SiCombo.Marker, SiCombo.Actor, 1, 10, "3", "10", 80));
        combo.Spent("9", 20, new([Other]));
        combo.Observe(Row(SiCombo.Marker, SiCombo.Actor, 2, 20, "3", "10", 85));
        combo.Observe(Row(SiCombo.Cast,SiCombo.Actor,3,60,"3"));
        signal.Observe(4, new(4, 60, "skill_cast", Obj($$"""
            {"skill":"{{SiCombo.Area}}","owner_id":"5","phase":"start","skill_inst_id":"77"}
            """), Obj("{}")));
        combo.Observe(signal.Snapshot().Single());
        combo.Spent("8", 92, new([Other]));
        combo.Observe(Row(SiCombo.Marker,SiCombo.Actor,5,92,"3","12",160));
        const string calc = """
            "action_id":93,"calc_bb_values":{"88":{"combolayer_count":3},
            "89":{"atk_scale_count":3},"91":{"atk_scale_count":6.5}},
            """;
        var hit = Hit(SiCombo.Area,SiCombo.Actor,calc + """ "event_owner_id":"5", """);
        check(combo.Direct(Hit(SiCombo.Area,SiCombo.Actor,calc + """ "event_owner_id":"6", """)) == null &&
              combo.Direct(hit) is { Owners: [Provider,Provider,SiCombo.Actor] } result && Math.Abs(result.Fraction-3d/6.5)<1e-9,
            "Si keeps the highest spend at launch and owns exactly one independent potential layer");
        var expired = new SiCombo();
        expired.Spent("8",10,new([Provider]));
        expired.Observe(Row(SiCombo.Marker,SiCombo.Actor,1,10,"3","10",50));
        expired.Observe(Row(SiCombo.Cast,SiCombo.Actor,3,60,"3"));
        check(expired.Direct(hit) == null, "A marker expired before launch cannot be restored by a later finisher");
    }

    private static void PassiveFlameChain(Action<bool,string> check)
    {
        const string owner = MoltenFlame.Actor;
        var rows = new[] {
            Row(Fire,Provider,1,10,uid:"1",end:40,extra:""" "end_line_no":4, """),
            Row(Fire,Other,2,15),
            Row(MoltenFlame.Passive,owner,3,40,"3"),
            Row(MoltenFlame.Energy,owner,5,40,"3"),
            Row(MoltenFlame.Energy,owner,6,40,"3"),
            Row(MoltenFlame.Energy,owner,7,45,"3",bb:"""{"count":2}"""),
            Row(MoltenFlame.Full,owner,8,70,"3") };
        var hit = Ordinary(Hit(MoltenFlame.Skill+"_during_ult",owner,""" "action_id":72, """));
        var partial = new[] {
            Row(Fire,Provider,1,10,uid:"1",end:140),
            Row(Fire,Other,2,15),
            Row(Fire,"chr_left",3,20),
            Row(MoltenFlame.Passive,owner,4,40,"3"),
            rows[3],rows[4],rows[5],rows[6] };
        var inferred = ResourceAllocation.Apply(hit,partial);
        check(inferred.Totals.GetValueOrDefault(Provider)==12500 && inferred.Totals.GetValueOrDefault(Other)==12500 &&
            !inferred.Totals.ContainsKey("chr_left"),
            "A partial passive absorption without a counter consumes only the oldest granted layers");
        var ambiguous = ResourceAllocation.Apply(hit,partial.Append(Row(Fire,Provider,4,40,"9","4",150)).ToArray());
        check(!ambiguous.Totals.ContainsKey(Provider) && !ambiguous.Totals.ContainsKey(Other),
            "An ambiguous target cannot acquire a neighboring enemy's fire provenance");
        var paid = ResourceAllocation.Apply(hit,rows);
        check(paid.Totals[Provider]==12500 && paid.Totals[Other]==12500 && paid.Totals["chr_support"]==28000,
            "Teammate passive turns marked fire layers into molten flame for the empowered ultimate skill");
        check(!ResourceAllocation.Apply(hit,rows.Where(row=>Text(row,"event_key")!=MoltenFlame.Passive).ToArray()).Totals.ContainsKey(Provider),
            "Unmarked fire expiration cannot be assigned to a nearby energy gain");
        check(!ResourceAllocation.Apply(Ordinary(Hit(MoltenFlame.Skill+"_during_ult",owner,""" "action_id":43, """)),rows).Totals.ContainsKey(Provider),
            "The ordinary segment during the ultimate never spends molten flame");
    }

    private static void ArrowChain(Action<bool,string> check)
    {
        var book = new ResourceProvenance();
        var arrows = new Typhoeus();
        for (int i = 1; i <= 8; i++)
        {
            book.Observe(Row(Nature,Provider,i,2*i,uid:i.ToString(),end:2*i+1));
            arrows.Observe(Row(Typhoeus.Burst,Other,i,2*i+1),book);
        }
        arrows.Observe(Row(Typhoeus.Combo,Typhoeus.Actor,17,50),book);
        arrows.Observe(Row(Typhoeus.ArrowField,Typhoeus.Actor,18,60),book);
        arrows.Observe(Row(Typhoeus.Ammo,Typhoeus.Actor,19,70,bb:"""{"auto_enhance_rate":2.9}"""),book);
        var signals = new ResourceSignals();
        void Volley(int n)
        {
            signals.Observe(19, new(19,75,"skill_cast",
                Obj($$"""{"phase":"start","skill":"{{Typhoeus.Actor}}_floating_attack{{n}}","owner_id":"3"}"""),Obj("{}")));
            signals.Observe(19, new(19,75,"blackboard_calculation",
                Obj($$"""{"skill":"{{Typhoeus.Shot}}","action_id":3,"buff_inst_id":"77","key":"atk_scale_total","value_a":1.5,"value_b":1.6}"""),Obj("{}")));
            foreach (var signal in signals.Snapshot().TakeLast(2)) arrows.Observe(signal,book);
        }
        Volley(1);
        check(arrows.Direct(Hit(Typhoeus.Actor+"_combo_persistentdamage",Typhoeus.Actor))?.Weights?[Provider]==1
            && arrows.Effect(18)?.Weights?[Provider]==1, "Eight points feed combo and arrow-field status without intermediate payments");
        book.Observe(Row(Nature,Other,20,90,uid:"11",end:100));
        arrows.Observe(Row(Typhoeus.Forced,Typhoeus.Actor,21,100,uid:"77"),book);
        arrows.Observe(Row(Typhoeus.Consumption,Typhoeus.Actor,22,100,"3"),new ResourceProvenance());
        var shot = arrows.Direct(Hit(Typhoeus.Shot,Typhoeus.Actor,
            """ "action_id":24,"calc_bb_values":{"4":{"total_damage_rate":1},"13":{"total_damage_rate":2}}, """),book);
        var burst = arrows.Direct(Hit(Typhoeus.Forced,Typhoeus.Actor));
        check(shot?.Fraction == .375 && burst?.Weights?[Provider] == .5 && burst.Weights[Other] == .5,
            "Arrow pays only shot increment; the forced burst separates original arrow and newly consumed layer");
        check(arrows.Direct(Hit(Typhoeus.FreeShot,Typhoeus.Actor,""" "action_id":28, """))==null,
            "Free enhanced shots never spend inherited arrows");
        var second = Obj($$"""{"skill_key":"{{Typhoeus.Shot}}","target_actor_id":"9","ts_ms":100,"event_inst_id":"88","action_id":24}""");
        check(arrows.Direct(second)==null,"Missing shot coefficient never falls back to reload speed or another projectile");
        for (var n = 2; n <= 4; n++)
        {
            Volley(n);
            check(arrows.Direct(Hit(Typhoeus.Shot,Typhoeus.Actor,""" "action_id":24, """))?.Fraction==.375,
                "Each two-target volley spends one arrow at the measured enhancement rate");
        }
        Volley(1);
        check(arrows.Direct(Hit(Typhoeus.Shot,Typhoeus.Actor,""" "action_id":24, """))==null,
            "A fifth paid shot cannot reuse a spent arrow");
    }

    private static void SwordChain(Action<bool,string> check)
    {
        var signals = new ResourceSignals();
        void Signal(int line, int time, string type, string data) =>
            signals.Observe(line,new(line,time,type,Obj(data),Obj("{}")));
        Signal(3,30,"skill_cast",$$"""{"phase":"start","skill":"{{Qingting.Skill}}","owner_id":"5"}""");
        Signal(4,40,"blackboard_dynamic",$$"""{"skill":"{{Qingting.Skill}}","action_id":49,"value":1}""");
        Signal(5,50,"ability_spawn",$$$"""{"skill":"{{{Qingting.Spawn}}}","action_id":8,"detail":{"entity_id":"11"}}""");
        Signal(6,50,"ability_spawn",$$$"""{"skill":"{{{Qingting.Spawn}}}","action_id":9,"detail":{"entity_id":12}}""");
        Signal(7,80,"skill_cast",$$"""{"phase":"start","skill":"{{Qingting.Skill}}","owner_id":"5"}""");
        var strike = Ordinary(Hit(Qingting.Strike,Qingting.Actor));
        var status = new[] { Row(Fire,Provider,1,10,uid:"1",end:20),
            Row("buff_common_pulse_cryst_triggered",Other,2,20,uid:"2",end:40,bb:"""{"count":1}"""),
            Row(Qingting.Strike,Qingting.Actor,8,90,"12","77") };
        var result = ResourceAllocation.Apply(strike,status,signals.Snapshot());
        check(result.Totals[Provider]==12500 && result.Totals[Other]==12500,"Structured entity IDs bind a later strike to the correct inherited sword");
        Signal(9,95,"entity_die","""{"entity_id":"12"}""");
        check(ResourceAllocation.Apply(strike,status,signals.Snapshot()).Totals.Count==2,"A death signal removes the exact sword");
        var swords = new Qingting();
        void Send(string key,int time,string id = "8", string extra = "") =>
            swords.Observe(Row(key,Qingting.Actor,1,time,id,extra:extra));
        Send(Qingting.Skill,10);
        swords.Register("8", new StatusConsumption { Conduction = (20, 2, new Origin([Provider, Other])) });
        Send(Qingting.Generation,20,extra:""" "action_id":49,"value":2, """);
        foreach (var id in new[]{"11","12","13","13"}) Send(Qingting.Spawn,21,id);
        Origin? Sword(int id) => swords.Direct(Hit(Qingting.Strike,Qingting.Actor,$$""" "event_owner_id":"{{id}}", """));
        Send(Qingting.Skill,30);
        check(swords.Count==3 && new[] {11,12,13}.All(id => Sword(id)?.Weights?[Provider]==1d/3 && Sword(id)?.Weights?[Other]==1d/3),
            "Each sword carries its own creation history into later casts");
        for (int n = 0; n < 3; n++)
        {
            Send(Qingting.Free,40+10*n);
            Send(Qingting.UltSkill,41+10*n);
            for (int i=0; i<(n==2?1:3); i++) Send(Qingting.Spawn,42+10*n,(20+3*n+i).ToString());
        }
        check(swords.Count==9 && Sword(11)==null && Sword(12)!=null && Sword(13)!=null, "A missing removal falls back to the oldest entity in operation order");
        Send(Qingting.Remove,90,"13");
        check(swords.Count==8 && Sword(13)==null,"Removed swords no longer pay");
    }
}
