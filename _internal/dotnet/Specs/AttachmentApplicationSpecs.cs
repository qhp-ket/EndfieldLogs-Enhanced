using EndfieldLogs.Core.Resources;
using EndfieldLogs.Core.Tracing;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void RepeatedApplications(Action<bool, string> check)
    {
        const string guardOwner = "chr_0029_pograni";
        var squad = new Dictionary<string, string> { ["1"] = guardOwner, ["2"] = Minghe };
        static TraceEvent Application(int line, string key, bool start = false, int operation = 1,
            string target = "8", string actor = "1", string uid = "4294967295", int templateId = 267)
        {
            var row = $$"""
                {"buff_inst_id":"{{uid}}","template":"{{key}}","target_id":"{{target}}","source_actor_id":"{{actor}}",
                 "source_event":"{{(key == Guard ? "BattleOpTriggerAction" : "BattleOpAddBuff")}}",
                 "observation_kind":"creation_or_refresh","buff_num_id":{{templateId}}}
                """;
            return new(line, 10, start ? "buff_start" : "buff_creation",
                Obj(start ? row : """{"observation":""" + row + "}"),
                Obj($$"""{"session_id":"one","operation_seq":{{operation}}}"""));
        }

        // One operation produces four observations but only one placeholder start.
        var signals = new ResourceSignals(squad);
        signals.Observe(2, Application(2, Guard, start:true));
        signals.Observe(3, Application(3, Guard) with { CapturedAtMs = 120 });
        check(signals.Snapshot().Length == 0, "A paired start grants one layer even across two capture timestamps");
        for (int i = 4; i <= 6; i++) signals.Observe(i, Application(i, Guard));
        check(signals.Snapshot().Length == 3, "Repeated grants within one operation survive a live snapshot");
        var guard = ResourceAllocation.Apply(Ordinary(Hit(Crush)), [
            Row(Guard, Other, 1, 5, uid:"1", end:100), Row(Guard, guardOwner, 2, 10),
            Row(Crush, "chr_admin", 7, 100, uid:"77", bb:"""{"count":4}""")
        ], signals.Snapshot()).Totals;
        check(guard[guardOwner] == 50000 && !guard.ContainsKey(Other),
            "Four actual guard applications evict the old owner using the ordinary cap");

        var pulse = new ResourceSignals(squad);
        pulse.Observe(2, Application(2, Pulse, start:true));
        pulse.Observe(3, Application(3, Pulse));
        pulse.Observe(4, Application(4, Pulse, operation:2));
        pulse.Observe(5, Application(5, Pulse, operation:3));
        pulse.Observe(6, Application(6, Pulse, operation:4, actor:"2"));
        pulse.Observe(7, new(7, 50, "blackboard_dynamic",
            Obj("""{"skill":"chr_0037_minghe_normalskill_2","buff_inst_id":"9","action_id":44,"value":5}"""), Obj("{}")));
        var thunder = ResourceAllocation.Apply(Ordinary(Hit(Explosion, Minghe,
            """ "dynamic_bb_values":{"7":1,"8":4}, """)), [
            Row(Pulse, guardOwner, 1, 10, uid:"1", end:50), Row(Pulse, guardOwner, 2, 10),
            Row(Conduct, Minghe, 8, 50, bb:"""{"count":4}"""),
            Row(Thunder, Minghe, 9, 50, uid:"2", end:100), Row(Crush, Other, 10, 100)
        ], pulse.Snapshot());
        check(Math.Abs(thunder.Totals[guardOwner] - 22500) < 1e-6,
            "Four pulse grants then one newer grant leave 3:1 before the independent conduction level");

        foreach (var key in new[] { MoltenFlame.Energy, Typhoeus.Energy, Typhoeus.Ammo })
        {
            var stream = new ResourceSignals(squad);
            stream.Observe(1, Application(1, key, start:true));
            stream.Observe(2, Application(2, key));
            stream.Observe(3, Application(3, key));
            var native = Application(4, key, start:true) with { Type = "buff_apply" };
            stream.Observe(4, native);
            stream.Observe(5, Application(5, key, uid:"10"));
            stream.Observe(6, Application(6, key, templateId:0));
            check(stream.Snapshot().Select(row => Number(row,"line_no")).SequenceEqual([3d,4d]),
                "Repeated named counter grants survive both wire formats without duplicating a snapshot: " + key);
        }

        foreach (var key in new[] { Guard, Pulse, Fire, Nature, "buff_common_energy_shard_attached_cryst" })
        {
            var stream = new ResourceSignals(squad);
            stream.Observe(1, Application(1, key, start:true));
            stream.Observe(2, Application(2, key, target:"9"));
            stream.Observe(3, Application(3, key, actor:"2"));
            stream.Observe(4, Application(4, key));
            stream.Observe(5, Application(5, key, uid:"123"));
            stream.Observe(6, Application(6, key, templateId:0));
            stream.Observe(7, Application(7, key, actor:"99"));
            var grants = stream.Snapshot();
            check(grants.Length == 3 && Text(grants[0], "target_actor_id") == "9" &&
                Text(grants[1], "source_character_key") == Minghe && Text(grants[2], "source_character_key") == "",
                $"Pair by target and source, skip snapshots and unnamed observations, preserve unknowns for {key}");
        }
    }
}
