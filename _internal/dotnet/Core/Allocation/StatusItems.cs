using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

// Item identity follows the arts donor. A status may outlive every buff that
// supplied its arts at application, so keep the breakdown with that snapshot.
internal static class StatusItems
{
    internal static Dictionary<string, EvidenceObject>? StaticSources(IReadOnlyDictionary<string, EvidenceObject> rows, bool itemDetails = false)
    {
        Dictionary<string, EvidenceObject>? result = null;
        foreach (var (owner, row) in rows)
        {
            if (row.Get("static_arts_strength_entries") is not EvidenceArray entries) continue;
            ItemAmounts points = default;
            foreach (var entry in entries.Items.OfType<EvidenceObject>())
            {
                var kind = GainPlan.ArtsItem(entry);
                points = points.Add(kind, Number(entry, "rate"), itemDetails ? ItemTerm.Static(kind, entry, "arts_strength") : default);
            }
            if (points.Total > 0) (result ??= [])[owner] = points.Export();
        }
        return result;
    }

    // Copy only affected roots. A loadout change can preserve the total number
    // of points while changing item ownership; keep it visible to the live cache.
    internal static IReadOnlyList<EvidenceObject> WithSources(IReadOnlyList<EvidenceObject> windows,
        IReadOnlyDictionary<string, EvidenceObject>? items)
    {
        if (items == null) return windows;
        EvidenceObject[]? result = null;
        for (int i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            var key = Text(window, "event_key");
            if (!StatusArtsIndex.Applies(key, "vuln_taken") && !StatusArtsIndex.Applies(key, "res")) continue;
            if (items.TryGetValue(Text(window, "source_character_key"), out var points))
                (result ??= windows.ToArray())[i] = new(new Dictionary<string, EvidenceValue>(window.Fields)
                    { ["_static_arts_items"] = points });
        }
        return result ?? windows;
    }

    internal static EvidenceObject Export(IReadOnlyDictionary<string, ItemAmounts> items) =>
        new(items.ToDictionary(pair => pair.Key, pair => (EvidenceValue)pair.Value.Export()));
    internal static Dictionary<string, ItemAmounts>? Read(EvidenceValue value) =>
        (value as EvidenceObject)?.Fields.ToDictionary(pair => pair.Key, pair => ItemAmounts.Read(pair.Value));

    // When the caster's arts stay in the status base, remove only identified
    // item points from that base. The item's fraction follows the status curve.
    internal static ItemAmounts RetainedFraction(StatusCredit status, double retained)
    {
        if (retained <= 0 || status.Arts?.Items?.GetValueOrDefault(status.Provider) is not { Total: > 0 } points)
            return default;
        var affected = 1 - Math.Clamp(status.FixedRate / status.FullRate, 0, 1);
        var final = StatusArts.Factor(retained);
        var original = StatusArts.Factor(Math.Max(0, retained - points.Total));
        var fraction = affected * (final - original) / status.Arts.Multiplier;
        return points * (fraction / points.Total);
    }

    internal static void Merge(Dictionary<string, EvidenceValue> fields, Dictionary<string, ItemAmounts> support)
    {
        void MergeRows(string key)
        {
            if (!fields.TryGetValue(key, out var value) || value is not EvidenceObject rows) return;
            foreach (var (owner, item) in rows.Fields)
                support[owner] = support.GetValueOrDefault(owner) + ItemAmounts.Read(item);
        }
        MergeRows("_nested_items");
        MergeRows("_status_base_items");
        fields.Remove("_status_base_items");
    }
}
