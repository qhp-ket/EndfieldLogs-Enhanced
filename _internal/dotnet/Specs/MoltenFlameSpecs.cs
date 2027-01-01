using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void MoltenCasts(Action<bool, string> check)
    {
        const string owner = MoltenFlame.Actor;
        const string normal = MoltenFlame.Skill, ultimate = MoltenFlame.UltSkill;
        var rows = new[] {
            Row(Fire, Provider, 1, 10, uid: "1", end: 20), Row(Fire, Other, 2, 11),
            Row(MoltenFlame.Absorb, owner, 3, 20),
            Row(MoltenFlame.Energy, owner, 4, 20, "3"),
            Row(MoltenFlame.Energy, owner, 5, 25, "3", bb: """{"count":4}""")
        };
        static EvidenceObject Cast(string key, int line, int id, int time)
        {
            ResourceSignals signals = new();
            signals.Observe(line, new(line, time, "skill_cast",
                Obj($$"""{"phase":"start","skill":"{{key}}","owner_id":"3","skill_inst_id":{{id}}}"""), Obj("{}")));
            return signals.Snapshot().Single();
        }
        static EvidenceObject Slash(string key, int action, int id, int time)
        {
            var hit = Hit(key, owner, $$""" "action_id":{{action}}, """);
            var fields = (Dictionary<string, EvidenceValue>)hit.Fields;
            fields["ts_ms"] = new EvidenceInteger(time);
            fields["event_inst_id"] = new EvidenceText(id.ToString());
            return hit;
        }
        foreach (var (key, action) in new[] { (normal, 36), (ultimate, 72) })
        {
            var cast = Cast(key, 6, 77, 60000);
            var marker = Row(MoltenFlame.Full, owner, 7, 60001, "3");
            var hit = Slash(key, action, 77, 61000);
            var input = Ordinary(hit);
            var area = input with { Hits = [input.Hits[0], input.Hits[0]], Totals = new Dictionary<string,double>
                { [owner] = 200000, ["chr_support"] = 56000 } };
            var sources = new EndfieldLogs.Core.Allocation.ContributionSources(area.Hits, true);
            var multi = ResourceAllocation.Apply(area, [.. rows, marker], [cast], sources: sources);
            check(Units(sources, multi, Provider, key) == 1 && Units(sources, multi, Other, key) == 1 &&
                Units(sources, multi, owner, key) == 2, "One four-layer spend for multiple empowered hits: " + key);
            var result = ResourceAllocation.Apply(input, [.. rows, marker], [cast]);
            check(result.Totals[Provider] == 12500 && result.Totals[Other] == 12500 && result.Totals[owner] == 75000
                && result.Totals["chr_support"] == 28000, "Molten stock survives a minute in combat: " + key);
            check(ResourceAllocation.Apply(Ordinary(hit), rows[..4], [cast]).Totals[Other] == 12500,
                "A confirmed empowered action can recover missing full markers without reweighting unknown layers");
            check(ResourceAllocation.Apply(Ordinary(hit), [.. rows, marker], [cast, Cast(key, 9, 78, 60800)]).Totals.Count == 2,
                "A refreshed slot cannot spend the previous cast's resources");
            check(ResourceAllocation.Apply(Ordinary(hit), [.. rows, Row(MoltenFlame.Reset, owner, 6, 90), marker],
                [Cast(key, 7, 77, 60000)]).Totals.Count == 2, "Out-of-combat reset invalidates retained layers");
            check(ResourceAllocation.Apply(Ordinary(Slash(key, action == 36 ? 72 : 36, 77, 61000)), [.. rows, marker], [cast])
                .Totals.Count == 2, "The normal and ultimate action IDs cannot be exchanged");
        }

        var ended = Row(MoltenFlame.Energy, owner, 4, 20, "3", bb: """{"count":2}""",
            extra: """ "end_line_no":6, """, end: 40);
        var interrupted = ResourceAllocation.Apply(Ordinary(Slash(normal, 36, 77, 100)),
            [.. rows[..3], ended, rows[4]], [Cast(normal, 7, 77, 60)]);
        check(interrupted.Totals.Count == 2, "An ended stock cannot fund a later hit just because its cast is empowered");
        var captured = ResourceAllocation.Apply(Ordinary(Slash(normal, 36, 77, 100)),
            [.. rows[..3], ended, rows[4]], [Cast(normal, 5, 77, 30)]);
        check(captured.Totals[Provider] == 12500, "Removal settles the current cast even before the attack lands");
        var flame = new MoltenFlame();
        var target = new ResourceProvenance();
        void Feed(EvidenceObject row) { flame.Observe(row, target); target.Observe(row); }
        foreach (var row in rows) Feed(row);
        Feed(Cast(ultimate, 6, 77, 70));
        Feed(Row(MoltenFlame.Full, owner, 7, 71, "3"));
        Feed(Row(MoltenFlame.Energy, owner, 8, 75, "3"));
        check(flame.Direct(Slash(ultimate, 43, 77, 76)) == null && flame.Direct(Slash(ultimate, 58, 77, 77)) == null
            && flame.Direct(Slash(normal, 36, 77, 77)) == null, "Only the extra hit of the current form can spend stock");
        Feed(Row(MoltenFlame.Burn, owner, 9, 80, uid: "66", extra: """ "source_skill_key":"chr_0016_laevat_combo_skill", """));
        Feed(Row(MoltenFlame.Burn, owner, 10, 81, uid: "67", end: 500));
        var first = flame.Direct(Slash(ultimate, 72, 77, 82));
        check(first != null && flame.Direct(Slash(MoltenFlame.Burn, 0, 66, 83)) == null
            && flame.Direct(Slash(ultimate, 72, 78, 83)) == null, "Different skill, burn and instance cannot borrow the spend");
        Feed(Row(Fire, Provider, 11, 84, uid: "2", end: 85));
        Feed(Row(MoltenFlame.Absorb, owner, 12, 85));
        Feed(Row(MoltenFlame.Energy, owner, 13, 85, "3"));
        flame.End(rows[3]);
        check(flame.Direct(Slash(ultimate, 72, 77, 86)) == first, "A second target reuses the same spend");
        Feed(Cast(normal, 14, 78, 87));
        Feed(Row(MoltenFlame.Full, owner, 15, 88, "3"));
        var next = flame.Direct(Slash(normal, 36, 78, 90));
        check(next?.Shares().Single() is { Key: Provider, Value: .25 } && flame.Direct(Slash(MoltenFlame.Burn, 0, 67, 120)) == first,
            "Only gains after removal survive, and a previous burn keeps its own source");
    }
}
