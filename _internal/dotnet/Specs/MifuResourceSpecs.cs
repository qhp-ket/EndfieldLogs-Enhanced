using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void Kaitian(Action<bool,string> check)
    {
        const string actor = MifuKaitian.Actor;
        var signals = new ResourceSignals();
        void Cast(int line, string skill, string phase) => signals.Observe(line, new(line, line * 10, "skill_cast",
            Obj($$"""{"skill":"{{skill}}","phase":"{{phase}}","owner_id":"1","skill_inst_id":"77"}"""), Obj("{}")));
        Cast(2, MifuKaitian.Chase, "start");
        Cast(9, MifuKaitian.Chase, "end");
        Cast(10, MifuKaitian.Skill, "start");
        var records = new[] {
            Row(Guard,Provider,1,10,uid:"100",end:70), Row(Guard,Provider,3,30),
            Row(Guard,Other,4,40), Row(Guard,Other,5,50),
            Row(MifuKaitian.Unlock,actor,6,70,"1",extra:""" "end_line_no":11, """),
            Row(Crush,actor,7,70,uid:"9",bb:"""{"count":4}"""),
            Row(Guard,actor,8,70,uid:"101") };
        var hit = Ordinary(Hit(MifuKaitian.Skill,actor,""" "action_id":55, """));
        var result = ResourceAllocation.Apply(hit, records, signals.Snapshot());
        check(result.Totals[Provider] == 25000 && result.Totals[Other] == 25000 && result.Totals[actor] == 50000 &&
            result.Totals["chr_support"] == 28000, "Kaitian inherits spent guard once, independent of new stacks and ordinary buffs");
        check(ResourceAllocation.Apply(hit,records,signals.Snapshot(),new(IncludeMifuKaitian:false)) == hit &&
            ResourceAllocation.Apply(hit,records.Where(r=>Text(r,"event_key")!=MifuKaitian.Unlock).ToArray(),signals.Snapshot()) == hit &&
            ResourceAllocation.Apply(hit,records) == hit, "Disabled, missing unlock or missing cast never credits Kaitian");
        var wrong = Ordinary(Hit(MifuKaitian.Skill,actor,""" "action_id":54, """));
        check(ResourceAllocation.Apply(wrong,records,signals.Snapshot()) == wrong,
            "Kaitian only accepts the observed damage action");
        Cast(11, MifuKaitian.Skill, "start");
        check(ResourceAllocation.Apply(hit,records,signals.Snapshot()) == hit, "A second cast cannot reuse the unlock");

        // Different victims of a single cast may be hit at different timestamps.
        var skill = Row(MifuKaitian.Skill,actor,10,100,"1",extra:""" "phase":"start","skill_inst_id":"77", """);
        var book = new ResourceProvenance();
        var chain = new MifuKaitian();
        void Feed(EvidenceObject row)
        {
            book.Observe(row);
            chain.Observe(Text(row,"event_key"),row,book);
        }
        void Begin()
        {
            Feed(Row(MifuKaitian.Chase,actor,2,20,"1",extra:""" "phase":"start", """));
            Feed(records[4]);
        }
        Begin();
        Feed(Row(Guard,Other,3,30,"2","100",70));
        Feed(Row(Crush,actor,7,70,"2","9",bb:"""{"count":3}"""));
        Feed(Row(Guard,Provider,4,40,"3","101",70));
        Feed(Row(Crush,actor,8,70,"3","10",bb:"""{"count":4}"""));
        Feed(Row(Crush,actor,9,70,"4","11",bb:"""{"count":4}"""));
        Feed(skill);
        EvidenceObject Victim(string id, int time, string instance = "77") => Obj($$"""
            {"skill_key":"{{MifuKaitian.Skill}}","target_actor_id":"{{id}}","ts_ms":{{time}},"event_inst_id":"{{instance}}","action_id":55}
            """);
        var source = chain.Direct(Victim("5",120));
        check(source?.Weights?[Provider] == .125 && !source.Weights.ContainsKey(Other) &&
            chain.Direct(Victim("6",125)) == source && chain.Direct(Victim("6",125,"78")) == null,
            "Only maximum stacks fund the cast, preserving unknown tied victims and unknown layers");
        Feed(Row(MifuKaitian.Skill,actor,14,140,"1",extra:""" "phase":"end", """));
        check(chain.Direct(Victim("6",150)) == null, "Kaitian ends with its cast");
        var counts = new ResourceSignals();
        counts.Observe(7,new(7,70,"blackboard_dynamic",Obj("""{"skill":"buff_physical_crushed","owner_id":"8","value":4}"""),Obj("{}")));
        check(counts.Snapshot().Length == 0, "Missing action is not a confirmed crush count");
        counts.Observe(7,new(7,70,"blackboard_dynamic",Obj("""{"skill":"buff_physical_crushed","owner_id":"8","action_id":0,"value":4}"""),Obj("{}")));
        foreach (var (end, time, target, confirmed) in new[]{(70,70,"8",true), (71,70,"8",false), (70,71,"8",false), (70,70,"9",false)})
        {
            Begin();
            var fallback = new ResourceProvenance();
            fallback.Observe(Row(Guard,Provider,3,30,"8","102",end));
            chain.Observe(MifuKaitian.CrushCount,counts.Snapshot().Single(),fallback);
            chain.Direct(Obj($$"""{"skill_key":"buff_physical_do_crushed","target_actor_id":"{{target}}","ts_ms":{{time}},"action_id":3}"""));
            Feed(skill);
            var shares = chain.Direct(Victim("5",120))?.Shares().ToDictionary();
            check(confirmed ? shares?[Provider] == .25 : shares?.ContainsKey(Provider) != true,
                "Missing creation requires a matching Mifu crush hit and guard end");
        }
    }
}
