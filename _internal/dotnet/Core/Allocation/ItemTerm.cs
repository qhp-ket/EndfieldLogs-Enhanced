using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

// Slot and effect are deliberately independent. For example, one third affix
// can grant both permanent attack and a separate, triggered party attack buff.
public enum ItemComponent { None, First, Second, Third, WeaponTrigger, Equipment, Suit, SuitTrigger }

public readonly record struct ItemTerm(ItemComponent Component, string Effect, string? TriggerId = null)
{
    internal ItemGain Kind => Component switch
    {
        ItemComponent.First or ItemComponent.Second or ItemComponent.Third or ItemComponent.WeaponTrigger => ItemGain.Weapon,
        ItemComponent.Equipment => ItemGain.Equipment,
        ItemComponent.Suit or ItemComponent.SuitTrigger => ItemGain.Suit,
        _ => ItemGain.None
    };

    // Compact keys in the private history ledger. A part or an instance ID
    // never enters the key, so equal attributes on two pieces coalesce.
    internal string Key => (char)('0' + (int)Component) + Effect + (TriggerId == null ? "" : "|" + TriggerId);
    internal static ItemTerm Parse(string key)
    {
        if (key.Length < 2 || key[0] is < '1' or > '7') return default;
        var separator = key.IndexOf('|');
        return separator < 0 ? new((ItemComponent)(key[0] - '0'), key[1..])
            : new((ItemComponent)(key[0] - '0'), key[1..separator], key[(separator + 1)..]);
    }

    internal static ItemTerm Static(ItemGain kind, EvidenceObject entry, string zone) => kind switch
    {
        ItemGain.Weapon => new(Text(entry, "source_id").StartsWith("sk_wpn_", StringComparison.Ordinal)
            ? ItemComponent.Third : ItemComponent.Second, Attribute(zone, entry)),
        ItemGain.Equipment => new(ItemComponent.Equipment, Attribute(zone, entry)),
        ItemGain.Suit => new(ItemComponent.Suit, Attribute(zone, entry)),
        _ => default
    };

    internal static ItemTerm Trigger(ItemGain kind, EvidenceObject effect, string zone, string key) => kind switch
    {
        ItemGain.Weapon => new(ItemComponent.WeaponTrigger, Attribute(zone, effect), key),
        ItemGain.Suit => new(ItemComponent.SuitTrigger, Attribute(zone, effect), key),
        _ => default
    };

    private static string Attribute(string zone, EvidenceObject entry)
    {
        if (zone == "dmg_inc")
        {
            switch (Number(entry, "attr_type"))
            {
                case 17: return "normal";
                case 28: return "ultimate";
                case 32: return "skill";
                case 33: return "combo_skill";
            }
        }
        var element = Text(entry, "element");
        return zone is "atk" or "arts_strength" || element is "" or "all" ? zone : zone + "." + element;
    }
}
