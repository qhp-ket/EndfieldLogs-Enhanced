using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void IndependentLevels(Action<bool, string> check)
    {
        const string pelica = ConductionSignals.Pelica, z = Qingting.Actor;
        foreach (var enabled in new[] { false, true })
        foreach (var layers in new[] { 1, 2, 3, 4 })
        foreach (var actor in new[] { Minghe, z })
        {
            var book = new ResourceProvenance(new(IncludeSkillConverter: enabled));
            if (actor == z)
                book.Observe(Row(Conduct, pelica, 1, 1, uid: "1", end: 50, bb: """{"count":1,"consumed_layer":0}"""));
            for (var i = 0; i < layers; i++)
                book.Observe(Row(Pulse, Provider, 2+i, 10+i, uid: i == 0 ? "2" : "", end: 50));
            var rank = Math.Min(4, layers + 1);
            book.Observe(Row(Conduct, actor, 7, 50, end: 100, bb: $$"""{"count":{{rank}}}"""),
                actor == z ? new(layers, true) : null);
            var result = book.Conduction!.Value;
            var shares = result.Source.Shares().ToDictionary();
            var independent = 1d / rank;
            var provider = (1 - independent) * (enabled ? (double)layers / (layers + 1) : 1);
            check(result.Rank == rank && Math.Abs(shares[Provider] - provider) < 1e-10 &&
                Math.Abs(shares.Values.Sum() - 1) < 1e-10 &&
                (actor == Minghe || shares[pelica] == independent),
                $"Independent rank survives cap and vote option: {actor}/{layers}/{enabled}");
            if (actor == z)
                check(book.Effect(7)!.Shares().ToDictionary()[pelica] == independent,
                    "The converter option cannot change the previous provider's status credit");
        }

        var signals = new ResourceSignals();
        signals.Observe(4, new(4, 50, "blackboard_dynamic",
            Obj("""{"skill":"chr_0037_minghe_normalskill_2","buff_inst_id":"9","action_id":44,"value":5}"""), Obj("{}")));
        var missing = ResourceAllocation.Apply(Ordinary(Hit(Explosion, Minghe,
            """ "dynamic_bb_values":{"7":1,"8":4}, """)), [
                Row(Pulse, Provider, 1, 10, uid:"1", end:50), Row(Pulse, Provider, 2, 20), Row(Pulse, Provider, 3, 30),
                Row(Conduct, Minghe, 5, 50, bb:"""{"count":4}"""),
                Row(Thunder, Minghe, 6, 50, uid:"2", end:100), Row(Crush, Other, 7, 100)
            ], signals.Snapshot());
        check(Math.Abs(missing.Totals[Provider] - 22500) < 1e-6,
            "Action 44 confirms four inputs despite a missing owner and a capped rank");

        // Both variants apply one rank-four conduction after computing 4 + 1.
        // The previous conduction was created earlier but its upgrade is part of this cast.
        foreach (var (skill, read, upgrade) in new[] { (Qingting.Combo, 40, 43), (Qingting.UltCombo, 42, 45) })
        {
            var combo = new ResourceSignals();
            foreach (var (line, action, value) in new[] { (6, read, 4), (7, upgrade, 5) })
                combo.Observe(line, new(line, 50, "blackboard_dynamic", Obj($$"""
                    {"skill":"{{skill}}","buff_inst_id":"9","action_id":{{action}},"value":{{value}}}
                    """), Obj("{}")));
            const string arc = "chr_0007_ikut";
            var hit = Ordinary(Hit(arc + "_normal_skill", arc, """ "action_id":42, """));
            foreach (var enabled in new[] { false, true })
            {
                var totals = ResourceAllocation.Apply(hit, [
                    Row(Conduct, pelica, 1, 1, uid:"1", end:50, bb:"""{"count":1,"consumed_layer":0}"""),
                    Row(Pulse, Provider, 2, 10, uid:"2", end:50), Row(Pulse, Provider, 3, 20),
                    Row(Pulse, Other, 4, 30), Row(Pulse, Other, 5, 40),
                    Row(Conduct, z, 8, 50, uid:"3", end:100, bb:"""{"count":4}""")
                ], combo.Snapshot(), new(IncludeSkillConverter:enabled)).Totals;
                var perProvider = enabled ? 15000 : 18750;
                check(Math.Abs(totals[pelica] - 12500) < 1e-6 && Math.Abs(totals[Provider] - perProvider) < 1e-6 &&
                    Math.Abs(totals[Other] - perProvider) < 1e-6 && Math.Abs(totals.GetValueOrDefault(z) - (enabled ? 7500 : 0)) < 1e-6 &&
                    Math.Abs(totals[arc] - 50000) < 1e-6 && totals["chr_support"] == 28000,
                    "A capped 4+1 conversion keeps Pelica's quarter of the pool through the final hit");
            }
        }
    }

    private static void BatchOrder(Action<bool, string> check)
    {
        var refreshed = new ResourceProvenance();
        for (var i = 0; i < 4; i++)
            refreshed.Observe(Row(Pulse, Provider, i+1, 1+i, uid: i == 0 ? "1" : ""));
        refreshed.Observe(Row(Pulse, Other, 5, 19000));
        check(refreshed.Attached("pulse", 30000)?.Owners is [Provider, Provider, Provider, Other] &&
            refreshed.Attached("pulse", 39001) == null, "A capped application renews duration without creating a fifth owner");
        refreshed.Observe(Row(Pulse, Other, 6, 30000, uid:"1", end:45000, extra:""" "end_line_no":8, """));
        check(refreshed.Detach(8)?.Owners is [Provider, Provider, Provider, Other],
            "A repeated UID can confirm a late end without granting another layer");

        var guard = ResourceAllocation.Apply(Ordinary(Hit(Crush)), [
            Row(Guard, "chr_first", 1, 10, uid:"1", end:100),
            Row(Guard, Provider, 2, 20), Row(Guard, Provider, 3, 30), Row(Guard, Provider, 4, 40),
            Row(Guard, Other, 5, 50),
            Row(Guard, "chr_snapshot", 6, 60, uid:"1", end:100, extra:""" "snapshot_update":true, """),
            Row(Crush, "chr_admin", 7, 100, uid:"77", bb:"""{"count":4}""")
        ]).Totals;
        check(guard[Provider] == 37500 && guard[Other] == 12500 && !guard.ContainsKey("chr_first") &&
            !guard.ContainsKey("chr_snapshot"), "A new guard displaces only the oldest credit; snapshots never replace owners");

        var book = new ResourceProvenance();
        void Charge(int count, int time, string actor)
        {
            for (var i = 1; i < count; i++)
                book.Observe(Row(Pulse, actor, time+i, time-1, uid: i == 1 ? time.ToString() : "", end: time));
            book.Observe(Row(Conduct, Minghe, time+4, time, bb: $$"""{"count":{{count}}}"""));
        }
        const string oldest = "chr_oldest";
        book.Observe(Row(Pulse, oldest, 11, 9, uid:"10", end:10));
        book.Observe(Row(Pulse, oldest, 12, 9));
        book.Observe(Row(Pulse, "chr_partner", 13, 9));
        book.Observe(Row(Conduct, Minghe, 14, 10, bb:"""{"count":4}"""));
        book.Observe(Row(Thunder, Minghe, 15, 10, uid:"1", end:90000));
        Charge(4, 20, Provider);
        Charge(3, 30, Provider);
        Charge(3, 80000, Other);
        // No fresh attachment spend or layer gain. Refreshing the timer on
        // already full thunder must not displace another part of the oldest batch.
        Charge(1, 81000, Minghe);
        book.Observe(Row(Thunder, Minghe, 81005, 81000, uid:"1", end:90000,
            extra:""" "snapshot_update":true, """));
        book.Observe(Row(Crush, "chr_admin", 90000, 90000));
        var explosion = Obj($$$"""{"skill_key":"{{{Explosion}}}","character_key":"{{{Minghe}}}","ts_ms":90000,"dynamic_bb_values":{"7":1,"8":12}}""");
        var thunder = book.Direct(explosion);
        check(Math.Abs(thunder!.Weights![Other] - 3 * (4d/9) / 12) < 1e-10 &&
            Math.Abs(thunder.Weights[oldest] - 2 * (6d/16) / 12) < 1e-10 &&
            Math.Abs(thunder.Weights["chr_partner"] - 2 * (3d/16) / 12) < 1e-10 &&
            Math.Abs(thunder.Weights[Provider] - (4 * (9d/16) + 3 * (4d/9)) / 12) < 1e-10 &&
            Math.Abs(thunder.Weights.Values.Sum() - 1) < 1e-10,
            "4+4+3+3 becomes 2+4+3+3 and the oldest two slots retain the whole first batch's proportions");

        var potential = new PulsePotential();
        potential.Register(10, new([Provider, Other]));
        potential.Observe(Row(PulsePotential.Key, Minghe, 1, 10, "2", "1", 50, """{"adddamage":0.06}"""));
        potential.Observe(Row(PulsePotential.Key, Minghe, 2, 10, "2", "2", 200, """{"adddamage":0.06}"""));
        var bonus = potential.Bonus(Hit("attack", Minghe, """ "_resource_damage_factor":1.2, """));
        check(bonus!.Value.Source.Weights![Provider] == .5 && bonus.Value.Source.Weights[Other] == .5,
            "One potential batch retains both sources when one buff instance expires");

        foreach (var defeat in new[] { true, false })
        {
            const string owner = MoltenFlame.Actor;
            var result = ResourceAllocation.Apply(Ordinary(Hit(MoltenFlame.Skill, owner, """ "action_id":36, """)), [
                Row(MoltenFlame.Energy, owner, 1, 5, "3", bb:"""{"count":3}"""),
                Row(Fire, Provider, 2, 10, uid:"1", end:40, extra:""" "end_line_no":6, """),
                Row(Fire, Other, 3, 11), Row(Fire, Other, 4, 12),
                Row(defeat ? MoltenFlame.Absorb : MoltenFlame.Passive, owner, 5, 40, defeat ? "8" : "3"),
                Row(MoltenFlame.Energy, owner, 7, 40, "3"), Row(MoltenFlame.Full, owner, 8, 70, "3")
            ]);
            check(Math.Abs(result.Totals[Provider] - (defeat ? 12500d/3 : 12500)) < 1e-6 &&
                Math.Abs(result.Totals.GetValueOrDefault(Other) - (defeat ? 25000d/3 : 0)) < 1e-6,
                "Only one permanent slot is available. A defeat splits it by batch and sequential spends fill it in order");
        }

        foreach (var first in new[] { true, false })
        {
            var gains = new InspirationGains();
            var points = new List<Origin>();
            var native = new Origin([Typhoeus.Actor]);
            gains.Burst(2, "8", new([Provider]));
            gains.BurstGrant(3);
            gains.Observed(4, 1);
            gains.Burst(5, "9", new([Other]));
            if (first) gains.BurstGrant(6);
            gains.Observed(7, 1);
            gains.Apply(points, native);
            check(points.Count == 2 && (first
                ? points[0].Shares().Single().Key == Provider && points[1].Shares().Single().Key == Other
                : points[0].Weights?[Provider] == .5 && points[0].Weights?[Other] == .5 && points[1] == native),
                "Two burst grants are separate, one multi-target grant is mixed, and receipts never pay twice");

            var arrows = new Typhoeus();
            var victim = new ResourceProvenance();
            victim.Observe(Row(Nature, Provider, 1, 1, uid:"1", end:100));
            arrows.Observe(Row(Typhoeus.Energy, Typhoeus.Actor, 2, 10, "3", bb:"""{"count":7}"""), victim);
            void Mark(int line) => arrows.Observe(Row(Typhoeus.Consumption, Typhoeus.Actor, line, 100, "3"), victim);
            if (first) Mark(3);
            arrows.Observe(Row(Typhoeus.Forced, Typhoeus.Actor, 4, 100, "9", "4"), victim);
            if (!first) Mark(5);
            arrows.Direct(Hit(Typhoeus.Shot, Typhoeus.Actor, """ "action_id":24, """), victim);
            arrows.Observe(Row(Typhoeus.Combo, Typhoeus.Actor, 13, 100, "3"), victim);
            var combo = arrows.Direct(Hit(Typhoeus.Actor+"_combo_persistentdamage", Typhoeus.Actor));
            check(combo!.Weights!.GetValueOrDefault(Provider) == (first ? .125 : 0),
                "The earlier grant takes the final slot even if the shot resolves later");
        }
    }
}
