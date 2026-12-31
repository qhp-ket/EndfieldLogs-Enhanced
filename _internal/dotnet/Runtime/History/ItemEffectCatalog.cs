using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.History;

// A log can start after the loadout snapshot. Only a known effect id may
// recover the name in that case. Never turn a log-provided id into a path.
internal sealed class ItemEffectCatalog(ResourceFiles files)
{
    private readonly Lazy<Dictionary<string, string>> suits = new(() => SuitNames(files));
    private readonly Lazy<Dictionary<string, EvidenceObject>> weapons = new(() =>
        new WeaponCatalog(files).Entries.ToDictionary(row => "buff_" + row.Key, row => row.Value, StringComparer.Ordinal));

    internal string? Suit(string trigger) => Find(trigger, suits.Value);
    internal EvidenceObject? Weapon(string trigger) => Find(trigger, weapons.Value);

    internal static Dictionary<string, string> SuitNames(ResourceFiles files)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (var (id, passive, name) in new EquipmentCatalog(files).SuitPassives())
        {
            result["buff_equip" + id] = name;
            if (passive.StartsWith("passive_equipsuit_", StringComparison.Ordinal))
                result["buff_" + passive["passive_".Length..]] = name;
        }
        return result;
    }

    internal static T? Find<T>(string code, IReadOnlyDictionary<string, T>? entries) where T : class
    {
        if (entries == null || !(code.StartsWith("buff_wpn_", StringComparison.Ordinal) ||
            code.StartsWith("buff_equipsuit_", StringComparison.Ordinal))) return null;
        var key = code switch
        {
            "buff_equipsuit_critsuitatk_01" or "buff_equipsuit_critsuitdmg_01" => "buff_equipsuit_critsuit_01",
            "buff_equipsuit_expend_spelldamage" => "buff_equipsuit_expend_spell01",
            _ => code
        };
        while (key.Length > 8)
        {
            if (entries.TryGetValue(key, out var value)) return value;
            var index = key.LastIndexOf('_');
            if (index <= 0) break;
            key = key[..index];
        }
        return null;
    }
}
