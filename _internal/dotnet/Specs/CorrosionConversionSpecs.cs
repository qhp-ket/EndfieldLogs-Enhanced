using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.CorrosionConversion;

internal static partial class ResourceAttributionSpecs
{
    private static void CorrosionHits(Action<bool, string> check)
    {
        var rows = new[] {
            Row(Fire, Provider, 1, 10, uid: "1", end: 40),
            Row("buff_common_natural_fire_triggered", Other, 2, 40, uid: "2", end: 100, bb: """{"consumed_layer":1}"""),
            Row(Wrapper, Actor, 3, 100, uid: "3", bb: """{"rate":0.28}"""),
            Row(Physical, Actor, 4, 100, uid: "4", bb: """{"rate":0.28}"""),
            Row(Spell, Actor, 5, 100, uid: "5", bb: """{"rate":0.28}""") };
        var charge = Hit(Skill, Actor, """ "action_id":44,"skill_level":12, """);
        var hit = Hit("ally");
        var fields = (Dictionary<string, EvidenceValue>)hit.Fields;
        fields["rdps_contributions"] = Obj("""{"chr_admin":100000,"chr_0025_ardelia":28000}""");
        fields["line_no"] = new EvidenceInteger(14);
        fields["ts_ms"] = new EvidenceInteger(200);
        var ordinary = Ordinary(hit) with
        {
            Hits = [Ordinary(charge).Hits[0], Ordinary(hit).Hits[0]],
            Totals = new Dictionary<string, double> { [Actor] = 128000, ["chr_support"] = 28000, ["chr_admin"] = 100000 }
        };
        foreach (var line in new[] { 4, 5 })
        {
            fields["_resource_effects"] = new EvidenceArray([Obj(
                $$"""{"provider":"{{Actor}}","line":{{line}},"credit":28000,"rate":0.28}""")]);
            var result = ResourceAllocation.Apply(ordinary, rows);
            check(result.Totals[Actor] == 118000 && result.Totals[Provider] == 5000 && result.Totals[Other] == 5000 &&
                result.Totals["chr_admin"] == 100000 && result.Totals["chr_support"] == 28000,
                "Ardelia pays only from actual vulnerability credit, excluding her charge and potential bonus");
        }
        var chargeFields = (Dictionary<string, EvidenceValue>)charge.Fields;
        chargeFields["skill_level"] = EvidenceNull.Value;
        check(ResourceAllocation.Apply(ordinary, rows) == ordinary, "An unknown vulnerability baseline cannot fund a transfer");
        chargeFields["skill_level"] = new EvidenceInteger(12);
        // The charge can benefit from its own spell vulnerability. Its eligible
        // credit is 100000 * 0.20 / 1.28. The other 0.08 stays with Ardelia.
        chargeFields["_resource_effects"] = new EvidenceArray([Obj(
            """{"provider":"chr_0025_ardelia","line":5,"fraction":0.21875,"rate":0.28}""")]);
        var self = ResourceAllocation.Apply(Ordinary(charge), rows);
        check(self.Totals[Actor] == 92187.5 && Math.Abs(self.Totals[Provider] - 3906.25) < 1e-6 &&
            Math.Abs(self.Totals[Other] - 3906.25) < 1e-6 && self.Totals["chr_support"] == 28000,
            "Only the charge's actual spell vulnerability benefit, never its base damage, can fund a transfer");
        chargeFields.Remove("_resource_effects");
        check(ResourceAllocation.Apply(ordinary, rows.Where(r => r != rows[2]).ToArray()) == ordinary,
            "A generic vulnerability without the matching wrapper cannot spend corrosion");
        var replaced = rows.ToArray();
        replaced[1] = Row("buff_common_natural_fire_triggered", Other, 2, 40, uid: "2", end: 115);
        check(ResourceAllocation.Apply(ordinary, replaced) == ordinary, "Unconsumed corrosion does not fund a new buff");
        const string jue = "chr_0032_lizhiyan";
        replaced[1] = Row(ResourceRules.ForcedCorrosion,jue,2,40,uid:"2",end:100,
            extra:""" "source_skill_key":"chr_0032_lizhiyan_ultimate_skill", """);
        var independent = ResourceAllocation.Apply(ordinary,replaced);
        check(!independent.Totals.ContainsKey(Provider) && independent.Totals.GetValueOrDefault(jue)==10000,
            "Jue's innate ultimate corrosion supplies Ardelia without borrowing a coincident expiring layer");
        replaced[1] = Row(ResourceRules.ForcedCorrosion,Actor,2,40,uid:"2",end:100);
        check(ResourceAllocation.Apply(ordinary,replaced)==ordinary,
            "Ardelia's own forced corrosion never borrows the source of a coincident expiration");
        var extended = new CorrosionConversion();
        extended.Register(80, Other, new Origin([Provider]) { Until = 50 }, ResourceWeights.Default);
        var ledger = new Dictionary<int, Origin>();
        foreach (var row in rows.Skip(2)) extended.Observe(row, ledger);
        extended.Confirm(charge, ledger);
        check(ledger.Count == 0, "An expired corrosion cannot change a later vulnerability");
        extended.Register(100, Other, new Origin([Provider]) { Until = 50 }, ResourceWeights.Default);
        foreach (var row in rows.Skip(2)) extended.Observe(row, ledger);
        extended.Confirm(charge, ledger);
        check(ledger[4].Owners is [Other] && ledger[5].Owners is [Other],
            "When only the extension is still active its creator supplies the entire remaining corrosion");
        check(ResourceRules.StatusEffect(Physical, "physical", Actor) && ResourceRules.StatusEffect(Spell, "fire", Actor)
            && !ResourceRules.StatusEffect(Physical, "physical", Other) && !ResourceRules.StatusEffect(Wrapper, "fire", Actor),
            "Only Ardelia's matching physical and spell effects enter the status pool");
    }
}
