using System.Numerics;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Catalog;

// AKEData 1.7.2@12641590-7 SkillData. Only the listed HP units, identified by
// template, serverActionIndex and damageUnits index. No inferred masks or formulas.
internal static class MiminoDamage
{
    private const string Actor = "chr_0039_mimino";
    private const string Prefix = Actor + "_";
    private const string Source = "akedata_mimino_action_unit";
    private static readonly Dictionary<string, (string Number, int Action, int Index, string Element)> Units = new(StringComparer.Ordinal)
    {
        [Prefix + "attack1_projhit"] = ("4123", 0, 0, "physical"),
        [Prefix + "attack2_projhit"] = ("4124", 0, 0, "physical"),
        [Prefix + "attack2_robot_projhit"] = ("4125", 0, 0, "cryst"),
        [Prefix + "attack3_projhit"] = ("4126", 0, 0, "physical"),
        [Prefix + "attack4_projhit"] = ("4127", 0, 0, "physical"),
        [Prefix + "attack5_projhit"] = ("4128", 1, 1, "physical"),
        [Prefix + "power_attack"] = ("4309", 6, 0, "physical"),
        [Prefix + "plunging_attack_end"] = ("4328", 5, 0, "physical"),
        [Prefix + "normal_skill_abilityrange01"] = ("4354", 11, 0, "physical"),
        [Prefix + "normal_skill_abilityrange01combo"] = ("4460", 7, 0, "physical"),
        [Prefix + "normal_skill_abilityrange02"] = ("4355", 9, 0, "physical"),
        [Prefix + "combo_skill_projhit"] = ("4012", 1, 0, "physical"),
        [Prefix + "combo_skill_projhit01"] = ("5161", 1, 0, "physical"),
        [Prefix + "combo_skill_projhit02"] = ("5162", 2, 0, "physical"),
        [Prefix + "ultimate_skill"] = ("4016", 43, 0, "physical"),
        [Prefix + "ult1_projhit"] = ("4015", 0, 0, "physical"),
    };

    // All reviewed HP units use simple attack scaling except power_attack
    // (BreakingAttackCalculation, also linear). Never infer from a skill family.
    internal static bool Matches(EvidenceObject hit) =>
        hit.Get("damage_element_source") is EvidenceText { Value: Source }
        && hit.Get("character_key") is EvidenceText { Value: Actor }
        && hit.Get("skill_key") is EvidenceText key && Units.TryGetValue(key.Value, out var unit)
        && hit.Get("action_id") is EvidenceInteger action && action.Value == unit.Action
        && hit.Get("damage_unit_index") is EvidenceInteger index && index.Value == unit.Index
        && hit.Get("damage_element") is EvidenceText element && element.Value == unit.Element;

    internal static IReadOnlyDictionary<BigInteger, IReadOnlyList<SkillDamageUnit>> For(string key,
        IReadOnlyDictionary<string, string> numbers)
    {
        Dictionary<BigInteger, IReadOnlyList<SkillDamageUnit>> result = [];
        if (Units.TryGetValue(key, out var unit) && numbers.GetValueOrDefault(unit.Number) == key)
            result[unit.Action] = [new(new EvidenceInteger(unit.Index), unit.Element, "hp", null, null, null)
                { RequiredCharacter = Actor, ElementSource = Source }];
        return result;
    }
}
