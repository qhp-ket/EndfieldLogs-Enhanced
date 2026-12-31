using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

internal static class BattleEvidenceSpecs
{
    public static void Run(Action<bool, string> check)
    {
        var composition = ContributionComposition.Build((EvidenceObject)EvidenceJson.Parse("""
            {"participants":[
              {"character_key":"chr_a","total_rd":25,"rdmg_sources":{"attacker":25,"support":1e-10}},
              {"character_key":"chr_b","total_rd":100,"rdmg_sources":{"attacker":30,"support":50,"resource":20,
                "items":{"direct":{"weapon":20},"support":{"weapon":5,"equipment":14,"suit":16}}}}]}
            """));
        var first = composition.First();
        check(first.Total is { Fraction: 1 } total && total.Parts.Select(part => part.Amount).SequenceEqual([45d,25d,30d]) &&
            total.Parts.Sum(x => x.Fraction) == 1, "Personal totals include resource credit once and combine both item zones");
        check(first.Slot == 1 && first.Fraction == .8 && first.Zones.Select(z => z.Amount).SequenceEqual([50d,30d,20d]) &&
            first.Zones[0].Parts.Select(part => part.Amount).SequenceEqual([15d,5d,30d]) &&
            first.Zones[0].Parts[2] is { Name:"装备", Fraction:.6 } &&
            first.Zones[2].Parts.Select(x => x.Fraction).SequenceEqual([1d,0d,0d]) &&
            composition.SelectMany(actor => actor.Zones).All(zone => zone.Parts.Select(x => x.Name).SequenceEqual(["自身","武器","装备"])) &&
            composition[1].Zones.Count == 1, "Actors and zones rank by credit while all bars preserve self, weapon and equipment order");
        var events = (EvidenceArray)EvidenceJson.Parse("""[{"event_type":"damage","value":100,"rdps_basis_value":80,"rdps_contributions":[{"character_key":"support","value":20}]},{"event_type":"damage","value":50},{"event_type":"cast","value":1000}]""");
        var before = PythonSortedJson.Serialize(events); var result = BattleEvidence.Summary(events.Items.OfType<EvidenceObject>());
        check(result.Damage == 150 && result.Hits == 2 && result.Covered == 1 && result.Basis is null, "Missing basis remains unknown and casts never enter hit totals");
        check(result.Allocated == 20 && result.Contributions.Single().Percent == 100 && result.Contributions[0].Key == "support", "Allocation percentages use allocated rDMG; missing shares are never assigned to attacker");
        var mixed = (EvidenceObject)EvidenceJson.Parse("""
            {"battle":{"duration_ms":2000},"timeline_events":[
              {"event_type":"damage","ts_ms_from_start":0,"value":20.00004,"rdps_contributions":[
                {"character_key":"a","value":20,"rdmg_sources":{"attacker":17.00004,"support":3}}]},
              {"event_type":"damage","ts_ms_from_start":1000,"value":30.00004,"rdps_contributions":[
                {"character_key":"a","value":30,"rdmg_sources":{"attacker":10.00004,"support":4,"resource":16}}]}
            ]}
            """);
        var hits = ((EvidenceArray)mixed.Get("timeline_events")).Items.Cast<EvidenceObject>().ToArray();
        foreach (var order in new[] { hits, hits.Reverse().ToArray() })
        {
            var detail = BattleEvidence.Summary(order);
            check(detail.Contributions.Single() is { Support: 7, Resource: 16 } &&
                Math.Abs(detail.Allocated - 50.00008) < 1e-10,
                "Unchanged hits never clear a resource share, irrespective of hit order or four-decimal display rounding");
        }
        check(BattleEvidence.Summary([hits[0], hits[0]]).Contributions.Single().Resource == null &&
            Math.Abs(DamageSeries.Build(mixed).Points.Last().Values["a"] - 50.00008) < 1e-10,
            "Ordinary hits omit the resource zone and the cumulative curve preserves full precision");
        var missing = (EvidenceObject)EvidenceJson.Parse("""
            {"event_type":"damage","value":1,"rdps_contributions":[{"character_key":"a","value":1}]}
            """);
        check(BattleEvidence.Summary([hits[1], missing]).Contributions.Single().Sources == null,
            "A genuinely missing breakdown stays unknown");
        var invalid = (EvidenceArray)EvidenceJson.Parse("""[{"event_type":"damage","value":10,"rdps_contributions":[{"character_key":"a","value":"invalid"},{"character_key":"","value":100},{"character_key":"a","value":0}]}]""");
        var zero = BattleEvidence.Summary(invalid.Items.OfType<EvidenceObject>());
        check(zero.Covered == 1 && zero.Contributions.Single().Value == 0 && zero.Contributions[0].Percent == 0, "A known zero is evidence; invalid numeric values and absent identities are excluded");
        check(before == PythonSortedJson.Serialize(events), "Inspector projections never alter canonical evidence");
    }
}
