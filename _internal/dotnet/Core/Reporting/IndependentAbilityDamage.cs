using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

// These damage units have their own base. Applying ordinary attack scaling to
// them would credit the main stat twice or even attribute an unrelated stat.
internal static class IndependentAbilityDamage
{
    private const string DefenseHit = "buff_chr_0020_meurs_potential_1";

    internal static ItemAmounts Share(ReportHitInput hit, AbilityContribution items, int main, int sub, double talentRate = 0, TimedAbilityBonus temporary = default)
    {
        var key = Text(hit.Evidence, "skill_key");
        if (key is not (DefenseHit or "buff_common_fire_triggered" or "buff_common_pulse_triggered") ||
            hit.Evidence.Get("damage_calculation") is not EvidenceObject unit ||
            Text(unit, "source") != "current_typed_damage_unit" ||
            unit.Get("simpleCalculation") is not EvidenceBoolean { Value: false } ||
            unit.Get("atkCalculation") is not EvidenceObject calculation ||
            Text(calculation, "valueSource") != "AttackerOrHealer") return default;
        double? Value(int stat) => BuffEvidence.OptionalFloat(hit.Attributes.GetValueOrDefault(stat) ?? EvidenceNull.Value);
        double? Basic(int stat) => BuffEvidence.OptionalFloat(hit.BasicAttributes.GetValueOrDefault(stat) ?? EvidenceNull.Value);
        if (key != DefenseHit)
        {
            if (Text(calculation, "$type") != "Beyond.Gameplay.Core.PrimaryAttrCalculation" ||
                Text(calculation, "type") != "Sub" || calculation.Get("applyScale") is not EvidenceBoolean { Value: true } ||
                calculation.Get("valueScale") is not EvidenceObject scale ||
                scale.Get("useBlackboardKey") is not EvidenceBoolean { Value: false } ||
                !(Number(scale, "value") > 0) || Value(sub) is not (> 0 and var stat)) return default;
            return items.Points(sub, main, sub, stat, Basic(sub), temporary: temporary) * (1 / stat);
        }

        // 卡契尔 · 多重战备. Only the standalone unit reads defense; the
        // shockwave still uses attack. Its flat 300 and potential 2 stay personal.
        if (Text(hit.Evidence, "character_key") != "chr_0020_meurs" || items.Potential is not (>= 1 and var level) ||
            Text(calculation, "$type") != "Beyond.Gameplay.Core.MultiplyAttributeCalculation" ||
            Text(calculation, "attributeType") != "Def" || !Reads(calculation, "multiplier", "def_scale") ||
            !Reads(calculation, "addition", "dmg_base") || Value(3) is not (> 0 and var defense) ||
            Basic(3) is not (>= 0 and var basic) || !double.IsFinite(defense)) return default;
        var fixedDefense = basic + items.EquippedDefense + (level >= 2 ? 20 : 0);
        if (fixedDefense > defense + .001) return default;
        var equipment = items.DefenseItems;
        if (Value(42) is > 0 and var will)
        {
            var points = items.Points(42, main, sub, will, Basic(42));
            var steps = Math.Floor(will / 10);
            // A spawn panel may precede the permanent passive. Fill only a
            // proven missing increment. Never stack it on an unexplained delta.
            var extra = defense - fixedDefense;
            if (Math.Abs(extra) < .001 && talentRate > 0)
            {
                extra = steps * talentRate;
                defense += extra;
            }
            var perStep = Math.Abs(extra - steps) < .001 ? 1 : Math.Abs(extra - steps * 1.2) < .001 ? 1.2 : 0;
            if (talentRate > 0 && perStep != talentRate) perStep = 0;
            var lost = steps - Math.Floor((will - points.Total) / 10);
            if (points.Total > 0 && perStep > 0 && lost > 0)
                equipment += points * (lost * perStep / points.Total);
        }
        return equipment * (5 / (300 + defense * 5));
    }

    private static bool Reads(EvidenceObject expression, string operand, string key) =>
        expression.Get(operand) is EvidenceObject input && input.Get("useBlackboardKey") is EvidenceBoolean { Value: true }
        && Text(input, "blackboardKey") == key;
}
