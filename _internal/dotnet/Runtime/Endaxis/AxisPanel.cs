using System.Text.Json.Nodes;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;
using static EndfieldLogs.Runtime.Endaxis.EndaxisExport;

namespace EndfieldLogs.Runtime.Endaxis;

/// <summary>静态面板。装备和武器直接查询实战使用的本地数据包。</summary>
internal sealed class AxisPanel
{
    private readonly Dictionary<string, double> stats = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] Attributes = ["", "Str", "Agi", "Wisd", "Will"];
    private double Stat(string name) => stats.GetValueOrDefault(name);
    private void Add(string name, double amount) => stats[name] = Stat(name) + amount;
    private static double At(EvidenceValue? list, int index) => list is EvidenceArray a && index >= 0 && index < a.Items.Count
        ? BattleEvidence.Number(a.Items[index]) ?? 0 : 0;

    internal readonly double Attack, Crit, CritBonus, Intensity;
    internal readonly int Potential, Talent, Talent2;
    internal string Set { get; }
    internal string Weapon { get; } = "";
    private readonly double attackFactor;
    internal double Trait(string key) => Stat("trait." + key);
    internal double SetValue(string key) => Stat("set." + key);
    internal double WithAttackBonus(double increase) => Attack + attackFactor * increase;
    internal readonly int Level;
    internal AxisPanel(AxisOperator actor, JsonObject track, AxisRules rules, Action<string> warn)
    {
        var op = track["operator"];
        Potential = op.Int("potential");
        Talent = op?["talentStates"].Int("0") ?? 0;
        Talent2 = op?["talentStates"].Int("1") ?? 0;
        Level = op.Int("level", 90);
        if (!actor.Panel.TryGetValue(Level, out var panel)) throw new InvalidDataException("干员等级超出范围");
        var trust = Math.Clamp(op.Int("trustLevel", 4), 0, 4);
        Add("main", new[] { 0, 10, 25, 40, 60 }[trust]);
        double attack = panel[0];
        if (track["weapon"] is JsonObject w)
        {
            var weapon = rules.Weapon(w.Str("weaponSlug"), actor);
            if (weapon == null) warn(actor.Key + " 武器无法匹配，未计入属性");
            else
            {
                attack += At(weapon.Get("baseAtk"), w.Int("level", 90) - 1);
                int i = 0;
                foreach (var trait in Rows(weapon.Get("skilllist")).Take(2))
                {
                    var index = w["traitLevels"] is JsonArray levels && i < levels.Count ? levels[i]!.GetValue<int>() - 1 : 8;
                    foreach (var field in Rows(trait.Get("blackboard")))
                        Add(Text(field, "key"), At(field.Get("value"), index));
                    i++;
                }
                Weapon = w.Str("weaponSlug");
                var passive = Rows(weapon.Get("skilllist")).Skip(2).FirstOrDefault();
                var rank = w["traitLevels"] is JsonArray traits && traits.Count >= 3 ? traits[2]!.GetValue<int>() - 1 : 3;
                foreach (var field in Rows(passive?.Get("blackboard")))
                    Add("trait." + Text(field, "key"), At(field.Get("value"), rank));
                switch (Weapon)
                {
                    case "wpn_claym_0017": Add("phydam", Trait("phy_dmg_up")); break;
                    case "wpn_sword_0005": Add("atk", Trait("atk_up1")); break;
                    case "wpn_sword_0014": Add("spelldam", Trait("spell_dmg_up")); break;
                    case "wpn_sword_0007":
                        Add("atk", Trait("atk_up"));
                        Add("physpell", Trait("phy_spell_up"));
                        break;
                    default:
                        if (passive != null) warn(Weapon + " 仅计算基础攻击及前两项静态词条。");
                        break;
                }
            }
        }
        List<string> sets = [];
        foreach (var slot in new[] { "armor", "gloves", "accessory1", "accessory2" })
        {
            if (track["gears"]?[slot] is not JsonObject gear) continue;
            var item = rules.Gear(gear.Str("gearSlug"));
            if (item == null) { warn(actor.Key + " 未识别的装备 " + slot); continue; }
            sets.Add(Text(item, "suitID"));
            int i = 0;
            foreach (var field in Rows(item.Get("displayAttrModifiers")))
            {
                var rank = gear["artificingLevels"] is JsonArray levels && i < levels.Count ? levels[i]!.GetValue<int>() : 0;
                Add(Text(field, "packAttrType"), rank > 0 ? At(field.Get("enhancedAttrValues"), rank - 1) : Number(field, "attrValue") ?? 0);
                i++;
            }
        }
        Set = sets.GroupBy(s => s).FirstOrDefault(g => g.Count() >= 3)?.Key ?? "";
        if (Set != "")
        {
            var suit = rules.Suit(Set);
            if (suit?.Get("value") is EvidenceObject fields)
                foreach (var (key, value) in fields.Fields) Add("set." + key, BattleEvidence.Number(value) ?? 0);
            switch (Set)
            {
                case "suit_crush_fracture": Add("atk", SetValue("atk_up")); break;
                case "suit_pulse_cryst01": Add("physpell", SetValue("phy_spell_up")); break;
                case "suit_phy01" or "suit_atb01": break;
                default: warn(Set + " 未计入套装触发。"); break;
            }
        }
        if (actor.Slug == "chen-qianyu" && Potential >= 2)
        {
            Add("agi", 15);
            Add("phydam", .08);
        }
        double Attribute(int id, double extra) => Math.Floor(panel[id] + Stat(Attributes[id]) + extra);
        var main = Attribute(actor.Main, Stat("main") + Stat("mainattr"));
        var sub = Attribute(actor.Sub, Stat("sub"));
        attackFactor = attack * (1 + main * .005f + sub * .002f);
        Attack = attackFactor * (1 + Stat("atk") + Stat("atk_up"));
        Crit = Math.Clamp(.05 + Stat("CriticalRate") + Stat("crirate"), 0, 1);
        CritBonus = .5 + Stat("CriticalDamageIncrease");
        Intensity = Stat("PhysicalAndSpellInflictionEnhance") + Stat("physpell");
    }

    internal double Bonus(string element, string action)
    {
        var elementBonus = element switch
        {
            "Physical" => Stat("phydam"),
            "Pulse" => Stat("electrondam") + Stat("CrystAndPulseDamageIncrease"),
            "Cryst" => Stat("crystdam") + Stat("CrystAndPulseDamageIncrease"),
            "Fire" => Stat("firedam") + Stat("FireAndNaturalDamageIncrease"),
            "Natural" => Stat("naturaldam") + Stat("FireAndNaturalDamageIncrease"),
            _ => 0
        };
        var skill = action switch
        {
            "basicAttack" => "NormalAttack", "battleSkill" => "NormalSkill",
            "comboSkill" => "ComboSkill", "ultimate" => "UltimateSkill", _ => ""
        };
        return elementBonus + Stat(element + "DamageIncrease")
            + (element == "Physical" ? 0 : Stat("SpellDamageIncrease") + Stat("spelldam"))
            + (skill == "" ? 0 : Stat(skill + "DamageIncrease") + (skill == "NormalAttack" ? 0 : Stat("AllSkillDamageIncrease")));
    }
}
