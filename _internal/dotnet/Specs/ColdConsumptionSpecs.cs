using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;

internal static partial class ResourceAttributionSpecs
{
    private static void ColdHits(Action<bool, string> check)
    {
        const string last = "chr_0026_lastrite", yvonne = "chr_0017_yvonne";
        static EvidenceObject[] Stack(string element, int count) => Enumerable.Range(1, count)
            .Select(i => Buff("buff_common_energy_shard_attached_" + element, Provider, i, i == 1 ? "9" : "")).ToArray();

        var cold = Stack("cryst", 3);
        foreach (var action in new[] { 13, 25, 26 })
        {
            var hit = Hit(last + "_combo_skill", last, $$$"""
                "action_id":{{{action}}},"skill_level":12,"calc_bb_values":{"23":{"final_combo_atkscale":7.2}},
                "dynamic_bb_values":{"24":6},
                """);
            var result = ResourceAllocation.Apply(Ordinary(hit), cold);
            check(result.Totals.GetValueOrDefault(Provider) == (action == 25 ? 50000 : 0)
                && result.Totals["chr_support"] == 28000, "Only Last Rite's per-victim layer damage is shared: " + action);
            if (action == 25)
                check(Math.Abs(ResourceAllocation.Apply(Ordinary(hit), Stack("cryst", 2)).Totals[Provider] - 100000d / 3) < .001,
                    "Unknown cold layers keep their weight even when the combo counter sums several targets");
        }
        foreach (var (action, element) in new[] { (18, "cryst"), (27, "natural"), (52, "cryst"), (60, "natural") })
        {
            var hit = Hit(yvonne + "_normal_skill_projhit", yvonne, $$""" "action_id":{{action}},"skill_level":1, """);
            var result = ResourceAllocation.Apply(Ordinary(hit), Stack(element, 2));
            check(Math.Abs(result.Totals[Provider] - 50000d * 245 / 356) < .001,
                "Yvonne shares only freeze plus the consumed layers at the actual skill level: " + action);
            check(ResourceAllocation.Apply(Ordinary(hit), Stack(element == "cryst" ? "natural" : "cryst", 2)).Totals.Count == 2,
                "The consumed element must match the branch: " + action);
        }
        foreach (var action in new[] { 32, 64, 999 })
        {
            var hit = Hit(yvonne + "_normal_skill_projhit", yvonne,
                $$""" "action_id":{{action}},"skill_level":12,"dynamic_bb_values":{"19":3,"20":10}, """);
            check(ResourceAllocation.Apply(Ordinary(hit), cold).Totals.Count == 2, "No transfer on a plain or unknown hit: " + action);
        }
        var measured = Hit(yvonne + "_normal_skill_projhit", yvonne, """
            "action_id":52,"calc_bb_values":{"49":{"atk_scale_final":6}},"dynamic_bb_values":{"50":8.5,"51":10},
            """);
        check(ResourceAllocation.Apply(Ordinary(measured), cold).Totals[Provider] == 37500,
            "Measured pre- and post-freeze coefficients work without a skill level");
        var freeze = Buff("buff_common_cryst_cryst_frozen_triggered_do", yvonne, 5, "10", 600);
        var next = Buff("buff_common_energy_shard_attached_cryst", Other, 6, "11", 200);
        var replaced = ResourceAllocation.Apply(Ordinary(measured), [.. cold, freeze, next]);
        check(replaced.Totals.GetValueOrDefault(Provider) == 37500 && !replaced.Totals.ContainsKey(Other),
            "Yvonne uses the layers spent at forced freeze even when a new stack arrives before the hit");
        var book = new ResourceProvenance();
        foreach (var row in cold.Append(freeze).Append(next)) book.Observe(row);
        check(book.Direct(measured) != null && book.Direct(measured) == null && book.Attached("cryst", 150)?.Owners is [Other],
            "Paying the frozen batch once must not consume the following stack");
    }
}
