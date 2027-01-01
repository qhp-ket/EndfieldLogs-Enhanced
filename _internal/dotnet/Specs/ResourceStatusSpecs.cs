using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void DirectStatuses(Action<bool, string> check)
    {
        ThunderAreas(check);
        foreach (var actor in new[] { ConductionSignals.Pelica, "chr_0035_liino", Minghe })
        {
            var ledger = new ResourceProvenance(new(false, false));
            ledger.Observe(Row(Pulse,Provider,1,10,uid:"1",end:20));
            ledger.Observe(Row(Conduct,actor,2,20,uid:"2",end:90,bb:"""{"count":1}"""));
            check(ledger.Conduction?.Source.Owners is [var owner] && owner == actor &&
                ledger.Attached("pulse",20)?.Owners is [Provider] && ledger.Effect(2) == null,
                "Direct conduction records only its applier and leaves coincident attachments untouched");
        }
        var converted = Row(Conduct,ConductionSignals.Pelica,2,20,uid:"2",end:90,bb:"""{"count":1}""",
            extra:""" "raw_event_key":"buff_common_pulse_fire_triggered", """);
        check(DirectSource(converted) == null, "A normalized elemental reaction must retain its consumed source");
        foreach (var actor in new[] { "chr_0014_aurora", "chr_0017_yvonne" })
        {
            var book = new ResourceProvenance(new(false, false));
            book.Observe(Row(Nature, Provider, 1, 10, uid:"1", end:20));
            book.Observe(Row(ForcedFreeze, actor, 2, 20, uid:"2", end:22,
                bb:"""{"count":1,"consumed_layer":0}"""));
            check(book.Attached("natural",20)?.Owners is [Provider],
                "A forced freeze does not spend a coincident unrelated attachment");
            book.Observe(Row(Frozen, actor, 3, 20, uid:"75", end:100));
            book.Observe(Row(Shatter, Other, 4, 100, uid:"77"));
            check(book.Direct(Hit(Shatter, Other))?.Owners is [var source] && source == actor,
                "Shattering an innate freeze inherits its author without a conversion vote");
        }
        const string wolf = "chr_0006_wolfgd";
        var extra = Hit(wolf + "_normal_skill_plus_projhit", wolf, """ "action_id":10, """);
        var burn = Row(MoltenFlame.Burn, "chr_0040_sweetpie", 2, 20, uid:"2", end:100);
        var result = ResourceAllocation.Apply(Ordinary(extra),
            [Row(Pulse, Provider, 1, 10, uid:"1", end:20),burn]);
        check(result.Totals.GetValueOrDefault("chr_0040_sweetpie") == 50000 && !result.Totals.ContainsKey(Provider),
            "The burn from three returned weapons is independent of an expiring pulse attachment");
        var missing = new ResourceProvenance();
        missing.Observe(Row(Conduct,Minghe,1,20,uid:"11",end:300,bb:"""{"count":4}"""),new(4,false));
        var shares = missing.Conduction!.Value.Source.Shares().ToDictionary();
        check(Math.Abs(shares[Minghe]-.4) < 1e-9 && Math.Abs(shares[""]-.6) < 1e-9,
            "An exact conversion counter reserves unidentified layers even if the whole input record is missing");
    }

    private static void ThunderAreas(Action<bool,string> check)
    {
        var signals = new ResourceSignals();
        void Trigger(int line, int target, int entity, int instance, int uid)
        {
            signals.Observe(line, new(line, 80, "ability_spawn", Obj($$$"""
                {"skill":"{{{Thunder}}}","owner_id":"{{{target}}}","event_inst_id":"{{{uid}}}",
                 "action_id":4,"detail":{"entity_id":"{{{entity}}}"}}
                """), Obj("{}")));
            signals.Observe(line+1, new(line+1, 80, "skill_cast", Obj($$"""
                {"skill":"{{Explosion}}","phase":"start","owner_id":"{{entity}}","skill_inst_id":"{{instance}}"}
                """), Obj("{}")));
        }
        Trigger(8,8,200,300,101);
        Trigger(10,9,201,301,102);
        EvidenceObject[] records = [
            Row(Pulse,Provider,1,10,"8","1",40), Row(Pulse,Other,2,10,"9","2",40),
            Row(Conduct,Minghe,3,40,"8","3",90,"""{"count":2}"""),
            Row(Conduct,Minghe,4,40,"9","4",90,"""{"count":2}"""),
            Row(Thunder,Minghe,5,40,"8","101",80),
            Row(Thunder,Minghe,6,40,"9","102",80),
            Row(Crush,"chr_mifu",7,80,"8","103")
        ];
        EvidenceObject Impact(int line, int owner, int instance, int target) => Obj($$$"""
            {"line_no":{{{line}}},"ts_ms":200,"skill_key":"{{{Explosion}}}","action_id":14,
             "character_key":"{{{Minghe}}}","target_actor_id":"{{{target}}}","event_owner_id":"{{{owner}}}",
             "event_inst_id":"{{{instance}}}","dynamic_bb_values":{"7":2,"8":4},
             "rdps_contributions":{"{{{Minghe}}}":100000,"chr_support":28000}}
            """);
        var input = new[] { Impact(12,200,300,9), Impact(13,201,301,8), Impact(14,200,300,8), Impact(15,201,300,9) };
        var ordinary = Ordinary(input[0]) with { Hits = input.Select(x=>Ordinary(x).Hits[0]).ToArray(),
            Totals = new Dictionary<string,double> { [Minghe]=400000, ["chr_support"]=112000 } };
        var sources = new EndfieldLogs.Core.Allocation.ContributionSources(ordinary.Hits, true);
        var result = ResourceAllocation.Apply(ordinary, records, signals.Snapshot(), sources: sources);
        check(Units(sources, result, Provider, Explosion) == .5 && Units(sources, result, Other, Explosion) == .5 &&
            Units(sources, result, Minghe, Explosion) == 3,
            "Two independent two-layer thunder detonations count four units even with splash and converter votes");
        double Share(int i,string actor) => Number(result.Hits[i].Evidence.Get("rdps_contributions") as EvidenceObject,actor);
        check(Share(0,Provider)==12500 && Share(0,Other)==0 && Share(2,Provider)==12500,
            "All victims of the same thunder explosion use the spawning target's charge, regardless of hit order");
        check(Share(1,Other)==12500 && Share(1,Provider)==0 && Share(3,Minghe)==100000,
            "Chain explosions do not require another crush and cannot borrow an overlapping cast ID");
        check(result.Totals.Values.Sum() == 512000 && result.Totals["chr_support"] == 112000,
            "Thunder area ownership conserves support credit and total rDMG");
        var single = new ThunderStock.Batch("101",80,1,new([Minghe]));
        var identity = Obj("""{"dynamic_bb_values":{"7":3.3,"9":8.19,"13":3.27}}""");
        check(single.Match(identity,true) == single.Source && single.Match(identity) == null &&
              (single with { Count = 2 }).Match(identity,true) == null &&
              single.Match(Obj("""{"dynamic_bb_values":{"7":3.3,"8":0,"9":8.19}}"""),true) == null,
            "Only an independently bound single thunder charge can omit the identity factor");
    }

    private static void SnapshotOwnership(Action<bool,string> check)
    {
        var input = Row(Pulse,Provider,1,5,uid:"1",end:40);
        var grant = Row(Conduct,Qingting.Actor,2,40,uid:"2",bb:"""{"count":1}""",
            extra:""" "snapshot_end_line_no":3, "snapshot_end_ts_ms":60, """);
        var next = Row(Conduct,Qingting.Actor,3,60,uid:"2",end:100,bb:"""{"count":1}""",
            extra:""" "snapshot_update":true, "end_line_no":10, """);
        const string arc = "chr_0007_ikut";
        var hit = Hit(arc+"_normal_skill",arc,""" "action_id":42, """);
        var totals = ResourceAllocation.Apply(Ordinary(hit),[input,grant,next]).Totals;
        check(totals.GetValueOrDefault(Provider) == 25000 && totals.GetValueOrDefault(Qingting.Actor) == 25000 &&
            Number(grant,"end_ts_ms") == 0, "The final snapshot ends the original status without changing the ordinary report");
        var support = Row(Fracture,"chr_support",2,40,uid:"2",bb:"""{"count":1}""",
            extra:""" "snapshot_end_line_no":3, """);
        var update = Row(Fracture,"chr_support",3,60,uid:"2",end:180,bb:"""{"count":1}""",
            extra:""" "snapshot_update":true, """);
        var boosted = Hit("hit",Other,""" "_resource_effects":[{"line":3,"provider":"chr_support","rate":0.2,"credit":20000}], """);
        var changed = ResourceAllocation.Apply(Ordinary(boosted),
            [Row(Guard,Provider,1,10,uid:"1",end:40),support,update]).Totals;
        check(changed.GetValueOrDefault(Provider) == 10000 && changed["chr_support"] == 18000 && changed[Other] == 100000,
            "The updated status line retains the first resource owners and spends only its support credit");
        var wrong = Row(Conduct,Qingting.Actor,3,60,uid:"3",end:100,bb:"""{"count":1}""",
            extra:""" "snapshot_update":true, "end_line_no":10, """);
        check(ResourceAllocation.Apply(Ordinary(hit),[input,grant,wrong]).Totals.Count == 2,
            "An unrelated observation cannot finish another status");
    }
}
