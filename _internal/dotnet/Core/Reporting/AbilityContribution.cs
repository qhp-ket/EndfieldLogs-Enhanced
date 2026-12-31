using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Core.Reporting.StaticLoadoutEvidence;

namespace EndfieldLogs.Core.Reporting;

// Main/sub are destinations, not fixed indices. The four attack conversion
// coefficients (76..79) follow Str/Agi/Wisd/Will (39..42) in the snapshot.
internal sealed class AbilityContribution
{
    private readonly record struct Bonus(double Weapon, double Equipment, double WeaponPercent, double EquipmentPercent, double Suit = 0);
    private readonly Bonus[] bonuses = new Bonus[6];
    private bool itemDetails;
    internal ItemAmounts DefenseItems => default(ItemAmounts).Add(ItemGain.Equipment, EquippedDefense,
        itemDetails ? new(ItemComponent.Equipment, "def") : default);
    internal double EquippedDefense { get; private set; }
    internal int? Potential { get; private init; }

    internal static AbilityContribution From(EvidenceObject row, StaticMultiplierDeriver multipliers, bool itemDetails = false)
    {
        var potential = BuffEvidence.OptionalFloat(row.Get("potential"));
        var result = new AbilityContribution
        {
            itemDetails = itemDetails,
            Potential = potential is >= 0 and <= 5 && potential == Math.Truncate(potential.Value) ? (int)potential.Value : null
        };
        var (index, value, relative, rate) = multipliers.WeaponAbility(row);
        if (index >= 0) result.bonuses[index] = new(value, 0, 0, 0);
        if (relative >= 0 && rate is > 0 and <= 1)
            result.bonuses[relative] = result.bonuses[relative] with { WeaponPercent = rate };
        result.AddSuit(row);
        foreach (var entry in Items(row.Get("equipment_baseline_attributes")).OfType<EvidenceObject>())
        {
            if (Text(entry.Get("source_type")) != "equip_baseline" ||
                Text(entry.Get("evidence_kind")) != "official_EquipTable_attribute_zero_or_exact" ||
                !Hash(entry.Get("source_table_sha256")) ||
                BuffEvidence.OptionalFloat(entry.Get("value")) is not (> 0 and var points) || !double.IsFinite(points)) continue;
            if (Same(entry.Get("attr_type"), 3) && Same(entry.Get("modify_attribute_type"), 0) &&
                Same(entry.Get("modifier_type"), 5))
            {
                result.EquippedDefense += points;
                continue;
            }
            int slot;
            var percent = false;
            if (entry.Get("attr_type") is EvidenceInteger type && type.Value >= 39 && type.Value <= 42 &&
                entry.Get("modify_attribute_type") is EvidenceNull && entry.Get("modifier_type") is EvidenceNull)
                slot = (int)type.Value - 39;
            else if (Same(entry.Get("attr_type"),0) &&
                (Same(entry.Get("modify_attribute_type"),1) || Same(entry.Get("modify_attribute_type"),2)) &&
                (Same(entry.Get("modifier_type"),5) || Same(entry.Get("modifier_type"),6)))
            {
                slot = Same(entry.Get("modify_attribute_type"),1) ? 4 : 5;
                percent = Same(entry.Get("modifier_type"),6);
            }
            else continue;
            ref var bonus = ref result.bonuses[slot];
            bonus = percent ? bonus with { EquipmentPercent = bonus.EquipmentPercent + points }
                : bonus with { Equipment = bonus.Equipment + points };
        }
        return result;
    }

    // Only one three-piece bonus can be active in four slots. The skill's
    // conditional secondary effect is independent of this fixed card bonus.
    private void AddSuit(EvidenceObject row)
    {
        var active = Items(row.Get("suit_effects")).OfType<EvidenceObject>()
            .Where(s => s.Get("active") is EvidenceBoolean { Value: true }).ToArray();
        if (active is not [var suit] || !Same(suit.Get("required_piece_count"), 3) ||
            !(Same(suit.Get("piece_count"), 3) || Same(suit.Get("piece_count"), 4))) return;
        var (slot, key) = Text(suit.Get("suit_id")) switch
        {
            "suit_str01" => (0, "str_up"), "suit_agi01" => (1, "agi_up"),
            "suit_wisd01" => (2, "wisd_up"), "suit_will01" => (3, "will_up"),
            _ => (-1, "")
        };
        if (slot >= 0 && suit.Get("value") is EvidenceObject board && Same(board.Get(key), 50))
            bonuses[slot] = bonuses[slot] with { Suit = 50 };
    }

    private static readonly string[] Names = ["str", "agi", "wisd", "will"];
    private static readonly string[] PercentNames = ["str_pct", "agi_pct", "wisd_pct", "will_pct"];

    // Attack converts whole points. Status actions read the unrounded panel, including
    // fractional gains from percentage gear. Never floor those before applying a cap.
    internal ItemAmounts Points(int type, int main, int sub, double observed, double? basic, bool whole = false, TimedAbilityBonus temporary = default)
    {
        if (type is < 39 or > 42 || basic is not >= 0 || !double.IsFinite(basic.Value) ||
            !double.IsFinite(observed)) return default;
        var fixedStat = bonuses[type - 39];
        var relative = type == main ? bonuses[4] : type == sub ? bonuses[5] : default;
        var weapon = fixedStat.Weapon + relative.Weapon;
        var equipment = fixedStat.Equipment + relative.Equipment;
        var suit = fixedStat.Suit;
        if (observed + 1e-6 < basic + weapon + equipment + suit) return default;
        double weaponExtra = 0, equipmentExtra = 0;
        var weaponPercent = relative.WeaponPercent + temporary.Total;
        var percent = weaponPercent + relative.EquipmentPercent;
        if (percent > 0)
        {
            // Only accept the percentage when removing it leaves the observed
            // character base plus whole flat points. Keep unknown modifiers out.
            var before = observed / (1 + percent);
            var flat = before - basic.Value;
            if (flat + .001 >= weapon + equipment + suit && Math.Abs(flat - Math.Round(flat)) < .001)
            {
                var beforePercent = basic.Value + Math.Round(flat);
                var extra = whole ? Math.Truncate(observed) - Math.Truncate(beforePercent)
                    : Math.Max(0, observed - beforePercent);
                // Both are BaseMultiplier terms. Split their combined effect after
                // rounding once, so a partial point cannot be credited twice.
                weaponExtra = extra * (weaponPercent / percent);
                equipmentExtra = extra * (relative.EquipmentPercent / percent);
            }
        }
        if (!itemDetails) return new(weapon + weaponExtra, equipment + equipmentExtra, suit);
        var name = Names[type - 39];
        var percentage = PercentNames[type - 39];
        var amounts = default(ItemAmounts).Add(ItemGain.Weapon, weapon, new(ItemComponent.First, name));
        if (weaponExtra > 0)
        {
            // Split only the already-verified effect, after the combined rounding.
            var unit = weaponExtra / weaponPercent;
            amounts = amounts.Add(ItemGain.Weapon, unit * relative.WeaponPercent, new(ItemComponent.Third, percentage))
                .Add(ItemGain.Weapon, unit * temporary.Break, new(ItemComponent.WeaponTrigger, "break_all"))
                .Add(ItemGain.Weapon, unit * temporary.Fragile, new(ItemComponent.WeaponTrigger, "fragile_all"));
        }
        return amounts
            .Add(ItemGain.Equipment, equipment, new(ItemComponent.Equipment, name))
            .Add(ItemGain.Equipment, equipmentExtra, new(ItemComponent.Equipment, percentage))
            .Add(ItemGain.Suit, suit, new(ItemComponent.Suit, name));
    }

    internal static void Attach(ReportHitInput input, EvidenceObject stats, AbilityContribution? items,
        Dictionary<string,EvidenceValue> fields, double talentRate = 0, TimedAbilityBonus temporary = default)
    {
        if (stats.Get("main_attr_type") is not EvidenceInteger m || stats.Get("sub_attr_type") is not EvidenceInteger s ||
            m.Value < 39 || m.Value > 42 || s.Value < 39 || s.Value > 42 || m.Value == s.Value) return;
        int main = (int)m.Value, sub = (int)s.Value;
        if (items != null && IndependentAbilityDamage.Share(input, items, main, sub, talentRate, temporary) is { Total: > 0 } share)
            fields["_stat_damage_items"] = share.Export();
        double? Get(int type) => BuffEvidence.OptionalFloat(input.Attributes.GetValueOrDefault(type) ?? EvidenceNull.Value);
        double? Basic(int type) => BuffEvidence.OptionalFloat(input.BasicAttributes.GetValueOrDefault(type) ?? EvidenceNull.Value);
        if (Get(main) is not (>= 0 and var a) || Get(sub) is not (>= 0 and var b) ||
            Get(main + 37) is not (>= 0 and var x) || Get(sub + 37) is not (>= 0 and var y)) return;
        var factor = 1 + Math.Truncate(a) * x + Math.Truncate(b) * y;
        ItemAmounts Whole(int type, double value) => items?.Points(type, main, sub, value, Basic(type), whole: true, temporary: temporary) ?? default;
        var attributed = Whole(main, a) * x + Whole(sub, b) * y;
        // 顿悟 changes the Wisd/Will attack coefficients themselves. Use the
        // observed values (including potential 3), never a second attack buff.
        if (input.Evidence.Get("character_key") is EvidenceText { Value: "chr_0015_lifeng" })
        {
            for (int type = 41; type <= 42; type++)
            {
                var coefficient = Get(type + 37) is > 0 and var observed ? observed : talentRate;
                if (type == main || type == sub || coefficient <= 0 || Get(type) is not (>= 0 and var value)) continue;
                factor += Math.Truncate(value) * coefficient;
                attributed += Whole(type, value) * coefficient;
            }
        }
        if (!double.IsFinite(factor)) return;
        fields["attack_ability_factor"] = new EvidenceReal(factor);
        if (attributed.Total > 0 && attributed.Total < factor)
            fields["_ability_items"] = (attributed * (1 / factor)).Export();
    }
}
