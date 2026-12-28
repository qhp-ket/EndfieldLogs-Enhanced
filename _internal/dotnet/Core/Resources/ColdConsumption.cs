using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Called only for the victim's stack ending on this hit. Action IDs distinguish
// independently recorded base hits from mixed hits with a resource increment.
internal static class ColdConsumption
{
    // AKEData SkillPatchTable 1.7.2, levels 1–12. These are coefficients in
    // percent, not skill costs. An unknown level never selects mastery by default.
    private static readonly (int Base, int Freeze, int Layer)[] YvonneRates = [
        (111, 67, 89), (122, 73, 98), (133, 80, 107), (144, 87, 116),
        (155, 93, 124), (167, 100, 133), (178, 107, 142), (189, 113, 151),
        (200, 120, 160), (214, 128, 171), (230, 138, 185), (250, 150, 200)];
    private static readonly int[] LastRiteLayer = [107, 117, 128, 139, 149, 160, 171, 181, 192, 205, 221, 240];

    private static int Count(double product, int scale, int observed)
    {
        if (product <= 0 || scale == 0) return observed;
        var layers = product * 100 / scale;
        return Math.Abs(layers - Math.Round(layers)) < .001 ? Layers(Math.Round(layers)) : 0;
    }

    internal static (int Layers, double Fraction) LastRite(EvidenceObject hit, int observed)
    {
        var action = Number(hit, "action_id");
        var dyn = hit.Get("dynamic_bb_values") as EvidenceObject;
        var calc = hit.Get("calc_bb_values") as EvidenceObject;
        var product = Number(calc?.Get("23") as EvidenceObject, "final_combo_atkscale");
        if (action == 25)
        {
            // 25 = per-layer damage only. 13 (spike) and 26 (base slash) do
            // not spend it. Action 24 accumulates across victims, not per hit.
            var level = Layers(Number(hit, "skill_level"));
            var count = Count(product, level > 0 ? LastRiteLayer[level - 1] : 0, observed);
            return count is >= 1 and <= 4 ? (count, 1) : default;
        }
        // Older combined projections have no action number.
        if (action != 0 || product <= 0 && Number(dyn, "23") <= 0) return default;
        var ice = Layers(Number(dyn, "24"));
        if (ice == 0) ice = observed;
        return ice is 3 or 4 ? (ice, 3d * ice / (2 + 3 * ice)) : default;
    }

    internal static (int Layers, double Fraction) Yvonne(EvidenceObject hit, string element, int observed)
    {
        var action = Number(hit, "action_id");
        var dyn = hit.Get("dynamic_bb_values") as EvidenceObject;
        if (action == 0)
        {
            // Earlier unnumbered records use the legacy blackboard pair.
            var count = Number(dyn, "20") > 0 ? Layers(Number(dyn, "19"))
                : Number(dyn, "44") > 0 ? Layers(Number(dyn, "43")) : 0;
            return count is >= 1 and <= 4 ? (count, (3d + 4 * count) / (8 + 4 * count)) : default;
        }
        // The potential and normal branches use different calculation slots.
        // 32 and 64 are unenhanced, even when a previous target left values.
        var keys = (action, element) switch
        {
            (18, "cryst") => ("14", "15", "16"),
            (27, "natural") => ("23", "24", "25"),
            (52, "cryst") => ("49", "50", "51"),
            (60, "natural") => ("57", "58", "59"),
            _ => default
        };
        if (keys.Item1 == null) return default;
        var calc = hit.Get("calc_bb_values") as EvidenceObject;
        var product = Number(calc?.Get(keys.Item1) as EvidenceObject, "atk_scale_final");
        var level = Layers(Number(hit, "skill_level"));
        var rates = level > 0 ? YvonneRates[level - 1] : default;
        var stacks = Count(product, rates.Layer, observed);
        if (stacks is < 1 or > 4) return default;
        var basis = Number(dyn, keys.Item2) - product;
        var total = Number(dyn, keys.Item3);
        if (product > 0 && basis > 0 && total > basis + product) return (stacks, 1 - basis / total);
        if (level == 0) return default;
        var extra = rates.Freeze + rates.Layer * stacks;
        return (stacks, (double)extra / (rates.Base + extra));
    }
}
