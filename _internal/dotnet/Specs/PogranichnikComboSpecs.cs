using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;
using static EndfieldLogs.Core.Resources.PogranichnikCombo;

internal static partial class ResourceAttributionSpecs
{
    private static void PogranichnikSlashes(Action<bool, string> check)
    {
        static EvidenceObject[] Trigger(int count, string consumer, string provider, int line, int time, int end)
        {
            var rows = Enumerable.Range(0, count).Select(i => Row(Guard, provider, line + i, time - 5,
                uid: i == 0 ? line.ToString() : "", end: time));
            return [.. rows, Row(consumer, Other, line + count, time, uid: "88", bb: $$"""{"count":{{count}}}"""),
                Row(Marker + count, Actor, line + count + 1, time, "3", count.ToString(), end)];
        }

        var signals = new ResourceSignals();
        void Launch(int line, string instance) => signals.Observe(line, new(line, 60, "skill_cast", Obj($$"""
            {"skill":"{{Cast}}","owner_id":"3","skill_inst_id":"{{instance}}","phase":"start"}
            """), Obj("{}")));
        Launch(10, "77");
        double Credit(int action, EvidenceObject[] records, string owner = "3")
        {
            var hit = Hit(Cast, Actor, $$""" "event_owner_id":"{{owner}}","action_id":{{action}}, """);
            var result = ResourceAllocation.Apply(Ordinary(hit), records, signals.Snapshot());
            if (result.Totals["chr_support"] != 28000 || Math.Abs(result.Totals.Values.Sum() - 128000) > 1e-7)
                throw new InvalidOperationException("Pogranichnik combo changed ordinary support or total damage");
            return result.Totals.GetValueOrDefault(Provider);
        }

        var fracture = Hit(Fracture, Other);
        ((Dictionary<string, EvidenceValue>)fracture.Fields)["event_inst_id"] = new EvidenceText("88");
        var paired = Ordinary(fracture) with
        {
            Hits = [Ordinary(fracture).Hits[0], .. new[] { 131, 138 }.Select(action =>
                Ordinary(Hit(Cast, Actor, $$""" "event_owner_id":"3","action_id":{{action}}, """)).Hits[0])],
            Totals = new Dictionary<string, double> { [Other] = 100000, [Actor] = 200000, ["chr_support"] = 84000 }
        };
        var meter = new EndfieldLogs.Core.Allocation.ContributionSources(paired.Hits, true);
        var projected = ResourceAllocation.Apply(paired, Trigger(4, Fracture, Provider, 1, 30, 65), signals.Snapshot(), sources: meter);
        check(Units(meter, projected, Provider, Fracture) == 4 && Units(meter, projected, Provider, Cast) == 4,
            "Pogranichnik's two bonus slashes spend their own marker once, independently of fracture");

        foreach (var (rank, first, second, third) in new[] { (1,184,0,0), (2,169,177,0), (3,146,154,161), (4,123,131,138) })
        {
            var rows = Trigger(rank, rank % 2 == 0 ? Fracture : Crush, Provider, 1, 30, 65);
            check(Credit(first, rows) == 0 && (second == 0 || Credit(second, rows) == 50000)
                && (third == 0 || Credit(third, rows) == 50000),
                $"Pogranichnik rank {rank} retains the first slash and shares only actual extra hits");
        }
        var high = Trigger(3, Crush, Provider, 1, 30, 65);
        var low = Trigger(2, Fracture, Other, 6, 40, 75);
        check(Credit(154, [.. high, .. low]) == 50000 && Credit(177, [.. high, .. low]) == 0,
            "The highest active marker wins over a later lower rank");
        check(Credit(154, Trigger(3, Crush, Provider, 1, 30, 55)) == 0 && Credit(154, high, "4") == 0 &&
            Credit(154, high[..^1]) == 0 && Credit(154, [high[^1]]) == 0 && Credit(138, high) == 0,
            "Expired, unmatched, incomplete or inconsistent combo evidence never transfers damage");
        Launch(11, "78");
        check(Credit(154, high) == 0, "The next combo cannot spend the previous marker");

        Origin? MissingCreation(string victim, int tick, int end)
        {
            var combo = new PogranichnikCombo(default);
            var book = new ResourceProvenance();
            book.Observe(Row(Guard, Provider, 1, 10, uid: "1", end: end));
            book.Observe(Row(Guard, Provider, 2, 15));
            combo.Observe(Row(MifuKaitian.CrushCount, "", 3, 30, extra: """ "value":2, """), book);
            combo.Observe(Row(Marker + "2", Actor, 4, 30, "3", "11", 65), book);
            combo.ConfirmCrush(Obj($$"""{"target_actor_id":"{{victim}}","ts_ms":{{tick}},"action_id":3}"""));
            combo.Observe(Row(Cast, Actor, 6, 60, "3", extra: """ "skill_inst_id":"77", """), book);
            return combo.Direct(Hit(Cast, Actor, """ "event_owner_id":"3","action_id":177, """));
        }
        check(MissingCreation("8", 30, 30) is { Owners: [Provider, Provider] } &&
            MissingCreation("9", 30, 30) == null && MissingCreation("8", 31, 30) == null &&
            MissingCreation("8", 30, 35) == null,
            "Without a creation record the counter requires matching victim, guard end and actual crush hit");
    }
}
