using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Effects;

internal static class MiminoEffects
{
    internal const string Character = "chr_0039_mimino";
    internal const string Amplification = "buff_common_affixes_enhance_physical";
    internal const string Vulnerability = "buff_chr_0039_mimino_ultimate_skill_vulnerable_physical_kid";

    // The official decoder does not yet include the final vulnerability child.
    // Keep this projection outside BuffRootCatalog and prefer a decoded root once available.
    internal static IReadOnlyDictionary<string, EvidenceObject> ForAnalysis(ResourceFiles files,
        IReadOnlyDictionary<string, EvidenceObject> roots)
    {
        if (roots.ContainsKey(Vulnerability) || roots.Count == 0
            || files.ReadOnlyRelative($"data/akedata/buff/items/{Vulnerability}.json") is not EvidenceObject child
            || child.Get("id") is not EvidenceText { Value: Vulnerability }
            || child.Get("damageModifier") is not EvidenceArray { Items.Count: 0 }
            || child.Get("stackingSettings") is not EvidenceObject stack
            || stack.Get("stackingType") is not EvidenceText { Value: "HighPriority" }
            || !MatchesModifier(child, "PhysicalVulnerableDmgIncrease")) return roots;

        return new Dictionary<string, EvidenceObject>(roots, StringComparer.Ordinal)
        {
            [Vulnerability] = new(new Dictionary<string, EvidenceValue>(child.Fields)
                { ["_akedata_projection"] = new EvidenceBoolean(true) })
        };
    }

    // The field and the visual child are not extra multipliers. Use the common
    // enhancement's recorded rate, or the final child rate after Will and potentials.
    internal static bool MatchesModifier(EvidenceObject root, string name) =>
        root.Get("attributeModifier") is EvidenceObject attrs
        && attrs.Get("isConvertedAttribute") is EvidenceBoolean { Value: false }
        && attrs.Get("attributeModifiers") is EvidenceArray { Items: [EvidenceObject modifier] }
        && modifier.Get("attributeType") is EvidenceText type && type.Value == name
        && modifier.Get("modifyAttributeType") is EvidenceText { Value: "Specific" }
        && modifier.Get("formulaItem") is EvidenceText { Value: "BaseAddition" }
        && modifier.Get("param") is EvidenceObject param
        && param.Get("useBlackboardKey") is EvidenceBoolean { Value: true }
        && param.Get("blackboardKey") is EvidenceText { Value: "rate" };
}
