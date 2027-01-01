using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void QingtingChain(Action<bool,string> check)
    {
        const string z = Qingting.Actor, p = ConductionSignals.Pelica;
        var signals = new ResourceSignals();
        void Signal(int line, int ms, string type, string data) =>
            signals.Observe(line, new(line, ms, type, Obj(data), Obj("{}")));
        // The existing rank is Pelica's, not the owner of the new pulse. Both
        // operations end in the same packet, and conversion adds one optional vote.
        Signal(3,30,"blackboard_dynamic",$$"""{"skill":"{{Qingting.UltCombo}}","buff_inst_id":"15","action_id":42,"value":1}""");
        Signal(4,30,"blackboard_dynamic",$$"""{"skill":"{{Qingting.UltCombo}}","buff_inst_id":"15","action_id":45,"value":2}""");
        Signal(6,40,"skill_cast",$$"""{"skill":"{{Qingting.UltSkill}}","phase":"start","owner_id":"5"}""");
        Signal(7,50,"blackboard_dynamic",$$"""{"skill":"{{Qingting.UltSkill}}","action_id":49,"value":2}""");
        Signal(8,55,"ability_spawn",$$$"""{"skill":"{{{Qingting.Spawn}}}","action_id":8,"detail":{"entity_id":11}}""");
        Signal(9,55,"ability_spawn",$$$"""{"skill":"{{{Qingting.Spawn}}}","action_id":9,"detail":{"entity_id":12}}""");
        Signal(10,55,"ability_spawn",$$$"""{"skill":"{{{Qingting.Spawn}}}","action_id":9,"detail":{"entity_id":13}}""");
        Signal(11,60,"blackboard_calculation",$$"""{"skill":"{{Qingting.Area}}","action_id":0,"buff_inst_id":"77","key":"atk_scale_final","value_a":0.8,"value_b":0.2}""");
        Signal(12,70,"entity_die","""{"entity_id":"12"}""");
        var rows = new[] {
            Row(Conduct,p,1,10,uid:"30",end:30,bb:"""{"count":1,"consumed_layer":0}"""),
            Row(Pulse,Provider,2,20,uid:"31",end:30),
            Row(Conduct,z,5,30,uid:"32",end:50,bb:"""{"count":2,"consumed_layer":0}""")
        };
        EvidenceObject Range(int action) => Hit(Qingting.Area,z,$$""" "action_id":{{action}}, """);
        CheckResourceFork(check, Ordinary(Range(19)), rows, 6, 35, signals.Snapshot());
        foreach (var action in new[] {17,19,28})
        {
            var hit = Ordinary(Range(action));
            var result = ResourceAllocation.Apply(hit,rows,signals.Snapshot());
            // Two thirds of the batch depend on conduction, as does 20% of the remaining third.
            // Pelica owns one whole rank. Only the other rank shares the converter vote.
            check(Math.Abs(result.Totals[Provider]-27500d/3)<1e-6 && Math.Abs(result.Totals[p]-55000d/3)<1e-6 &&
                Math.Abs(result.Totals[z]-72500)<1e-6 && result.Totals["chr_support"]==28000,
                $"Ultimate strike {action} uses the cast snapshot, not the pool after a sword's death");
            var off = ResourceAllocation.Apply(hit,rows,signals.Snapshot(),new(IncludeSkillConverter:false));
            check(Math.Abs(off.Totals[Provider]-55000d/3)<1e-6 && Math.Abs(off.Totals[p]-55000d/3)<1e-6,
                "Disabling conversion leaves both original pulse and upgraded rank intact");
        }
        check(ResourceAllocation.Apply(Ordinary(Range(18)),rows,signals.Snapshot()).Totals.Count==2 &&
            ResourceAllocation.Apply(Ordinary(Range(19)),rows,signals.Snapshot().Where(r=>Text(r,"event_key")!=Qingting.Area).ToArray()).Totals.Count==2,
            "Unknown actions and hits without a matching ability instance cannot borrow a cast");

        var book = new ResourceProvenance();
        book.Observe(Row(Pulse,Provider,1,10,uid:"9",end:30));
        book.Observe(Row(Conduct,p,2,30,uid:"10",end:30,bb:"""{"count":1,"consumed_layer":0}"""));
        check(book.Attached("pulse",30)?.Owners.Single()==Provider && book.Effect(2)==null,
            "A direct Pelica rank cannot spend an unrelated pulse ending at the same time");
        book.Observe(Row(ConductionSignals.PulseBurst,Other,3,30));
        book.Observe(Row(Conduct,z,4,30,uid:"11",end:50,bb:"""{"count":2}"""),new(2,false));
        check(book.Conduction?.Source.Owners.SequenceEqual([Provider,Other,z])==true,
            "An observed same-element burst can supply exactly one independently confirmed missing layer");

        var swords = new Qingting();
        swords.Observe(Row(Qingting.Skill,z,1,10));
        var observed = new StatusConsumption { Conduction = (30, 1, new Origin([Provider])) };
        swords.Register("8", observed);
        swords.Observe(Row(Qingting.Generation,z,2,30,extra:""" "action_id":49,"value":1, """));
        check(observed.Conduction == null, "A sword spend clears the enemy's shared conduction stock");
        swords.Observe(Row(Qingting.Spawn,z,3,40,"11"));
        swords.Observe(Row(Qingting.Trigger,z,4,50,bb:"""{"atk_scale":0.54,"atk_up_final":0.09}"""));
        var native = swords.Direct(Hit(Qingting.Strike,z,""" "event_owner_id":"11", """));
        check(Math.Abs(native!.Weights![Provider]-7d/12)<1e-6,
            "The ordinary sword trigger already includes its increment in atk_scale");
        swords.Observe(Row(Qingting.Spawn,z,5,51,"12"));
        swords.Observe(Row(Qingting.Skill,z,6,60));
        swords.Register("8", new() { Conduction = (70, 2, new Origin([Other])) });
        swords.Observe(Row(Qingting.Generation,z,7,70,extra:""" "action_id":49,"value":2, """));
        swords.Observe(Row(Qingting.Trigger,z,8,80,bb:"""{"atk_scale":1,"atk_up_final":0.2}"""));
        var overlap = swords.Direct(Hit(Qingting.Strike,z,""" "event_owner_id":"12", """));
        check(Math.Abs(overlap!.Weights![Provider] - .45)<1e-9 && Math.Abs(overlap.Weights[Other] - .15)<1e-9,
            "Prior sword generation and current strike enhancement share only the 0.5 × 0.2 cross term");
        swords.Observe(Row(Qingting.Remove,z,9,81,"12"));
        check(swords.Direct(Hit(Qingting.Strike,z,""" "event_owner_id":"11", """))?.Weights?[Provider] == .45 &&
            swords.Direct(Hit(Qingting.Strike,z,""" "event_owner_id":"12", """))?.Weights?.ContainsKey(Provider) != true,
            "An observed removal affects only its own ID");

        foreach (var fullField in new[] { false, true })
        foreach (var potential in new[] { false, true })
        {
            var pool = new Qingting();
            pool.Observe(Row(Qingting.Skill,z,1,1));
            if (fullField)
                foreach (var id in new[] { "11", "12", "13" }) pool.Observe(Row(Qingting.Spawn,z,2,2,id));
            if (potential) pool.Observe(Row(Qingting.Extra,z,3,3,end:12));
            pool.Observe(Row(Qingting.Skill,z,4,10));
            pool.Register("8", new() { Conduction = (20, 4, new Origin([Provider])) });
            pool.Observe(Row(Qingting.Generation,z,5,20,extra:""" "action_id":49,"value":4, """));
            pool.Observe(Row(Qingting.Generation,z,6,20,extra:""" "action_id":50,"value":5, """));
            pool.Observe(Row(Qingting.Generation,z,7,20,extra:""" "action_id":53,"value":3, """));
            if (potential) pool.Observe(Row(Qingting.Generation,z,8,20,extra:""" "action_id":57,"value":4, """));
            var expected = (fullField ? 3d : 2d) / (potential ? 4 : 3);
            var count = potential ? 4 : 3;
            for (var i=0; i<count; i++) pool.Observe(Row(Qingting.Spawn,z,9+i,30,(20+i).ToString()));
            var first = pool.Direct(Hit(Qingting.Strike,z,""" "event_owner_id":"20", """));
            check(first?.Weights?[Provider] == expected && pool.Count == count + (fullField ? 3 : 0),
                "The no-conduction field threshold and extra potential sword survive the generation cap");
        }

        foreach (var expires in new[] { 10, 40 })
        {
            var pool = new Qingting();
            pool.Observe(Row(Qingting.Free, z, 1, 1, "1", end: expires, extra: """ "end_line_no":2, """));
            pool.Observe(Row(Qingting.UltSkill, z, 3, 10, "1"));
            var stock = new StatusConsumption { Conduction = (30, 1, new Origin([Provider])) };
            pool.Register("8", stock);
            pool.Observe(Row(Qingting.Generation, z, 4, 30, "1", extra: """ "action_id":49,"value":1, """));
            check((stock.Conduction == null) == (expires == 10), "An active free cast leaves conduction untouched");
            pool.Observe(Row(Qingting.Spawn, z, 5, 40, "51"));
            pool.Observe(Row(Qingting.Spawn, z, 6, 40, "52"));
            var triggered = pool.Direct(Hit(Qingting.UltStrike, z, """ "event_owner_id":"52", """));
            check(expires == 10 ? triggered?.Weights?[Provider] == .5 : triggered == null,
                "Only a live free-cast marker prevents conduction from funding the second sword");
        }
    }
}
