using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void ConsumptionOrder(Action<bool, string> check)
    {
        var guard = Ordinary(Hit(Crush));
        var transfer = ResourceAllocation.Apply(guard, [
            Row(Guard, Provider, 1, 10, uid: "1", end: 100, extra: """ "end_line_no":3, """),
            Row(Guard, Other, 4, 100, uid: "2", end: 200),
            Row(Crush, "chr_admin", 5, 100, uid: "77", bb: """{"count":1}""")]);
        check(transfer.Totals[Provider] == 50000 && !transfer.Totals.ContainsKey(Other),
            "A replacement guard in the same packet cannot pay for the previous crush");

        var target = new ResourceProvenance();
        var special = new SpecialResources();
        var first = Row(Nature, Provider, 1, 10, uid: "3", end: 100, extra: """ "end_line_no":3, """);
        target.Observe(first);
        special.Detach(first, target);
        target.Observe(Row(Nature, Other, 4, 100, uid: "4", end: 200));
        check(target.TakeNatural(100)?.Owners is [Provider] && target.TakeNatural(110)?.Owners is [Other],
            "A spent natural layer and a new layer stay separate even at identical timestamps");

        const string ratio = """ "dynamic_bb_values":{"7":3.3,"8":6.6}, """;
        var book = new ResourceProvenance();
        void Store(string actor, int line, int time, int end)
        {
            var pulse = Row(Pulse, actor, line, time - 5, uid: line.ToString(), end: time,
                extra: $$""" "end_line_no":{{line + 1}}, """);
            book.Observe(pulse);
            special.Detach(pulse, book);
            book.Observe(Row(Conduct, Minghe, line + 2, time, end: time + 900, bb: """{"count":2,"duration":18}"""));
            book.Observe(Row(Thunder, Minghe, line + 3, time, uid: (line + 3).ToString(), end: end));
        }
        Store(Provider, 1, 20, 90);
        check(book.Direct(Hit(Explosion, Minghe, ratio)) == null, "Merely generating thunder cannot fund an unconfirmed explosion");
        book.Observe(Row(Crush, "chr_admin", 5, 90));
        Store(Other, 6, 96, 110);
        var wave = book.Direct(Hit(Explosion, Minghe, ratio));
        check(wave?.Weights?.ContainsKey(Provider) == true && !wave.Weights.ContainsKey(Other),
            "An explosion uses only the batch actually consumed before a new generation");
        book.Observe(Row(Crush, "chr_admin", 12, 110));
        var hit = Hit(Explosion, Minghe, ratio);
        ((Dictionary<string, EvidenceValue>)hit.Fields)["ts_ms"] = new EvidenceInteger(111);
        check(book.Direct(hit)?.Weights?.ContainsKey(Other) == true && book.Direct(hit) == null,
            "A later detonation settles the new batch once");

        var arrows = new Typhoeus();
        var victim = new ResourceProvenance();
        victim.Observe(Row(Nature, Provider, 1, 5, uid: "1", end: 90));
        arrows.Observe(Row(Typhoeus.Burst, Other, 2, 90), victim);
        const string combo = Typhoeus.Actor + "_combo_persistentdamage";
        check(arrows.Direct(Hit(combo, Typhoeus.Actor)) == null, "An unspent point is not a combo");
        arrows.Observe(Row(Typhoeus.Combo, Typhoeus.Actor, 3, 90), victim);
        check(arrows.Direct(Hit(combo, Typhoeus.Actor))?.Weights?[Provider] == .125,
            "A combo uses the final point gained earlier in the same millisecond and preserves seven unknown shares");
        arrows.Observe(Row(Typhoeus.AirCombo, Typhoeus.Actor, 4, 95), victim);
        check(arrows.Direct(Hit(combo, Typhoeus.Actor))?.Weights?.ContainsKey(Provider) != true,
            "The spent point is unavailable to the next combo");
    }
}
