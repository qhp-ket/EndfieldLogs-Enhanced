using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

// History only. Keep the endpoint of each approved gain, never the entire effect window.
// The fourth field is the existing ItemTerm key and may itself contain a separator.
internal static class SkillGains
{
    internal static string Origin(EvidenceObject window) =>
        window.Get("_origin_skill") is EvidenceText resolved ? resolved.Value : Text(window, "source_skill_key");

    internal static string Id(string key, string skill, string zone, ItemTerm item = default)
    {
        // Packet projections carry per-occurrence suffixes, never a new type of gain.
        var suffix = key.IndexOf("::packet/", StringComparison.Ordinal);
        if (suffix >= 0) key = key[..suffix];
        return string.Concat(key, "|", skill, "|", zone, "|", item.Component == ItemComponent.None ? "" : item.Key);
    }

    internal static void Add(Dictionary<string, double> terms, string key, double amount)
    {
        if (amount > 0 && double.IsFinite(amount)) terms[key] = terms.GetValueOrDefault(key) + amount;
    }

    internal static EvidenceObject Export(Dictionary<string, double> amounts) =>
        new(amounts.ToDictionary(p => p.Key, p => (EvidenceValue)new EvidenceReal(p.Value), StringComparer.Ordinal));

    internal static EvidenceObject ExportOwners(Dictionary<string, Dictionary<string, double>> gains) =>
        new(gains.ToDictionary(p => p.Key, p => (EvidenceValue)Export(p.Value)));

    internal static void Capture(Dictionary<string, EvidenceValue> fields, Dictionary<string, Dictionary<string, double>> gains)
    {
        if (gains.Count != 0)
            fields["_skill_gains"] = ExportOwners(gains);
    }

    internal static void Credit(Dictionary<string, Dictionary<string, double>> gains, string owner, string id, double value)
    {
        if (!gains.TryGetValue(owner, out var terms)) gains[owner] = terms = [];
        Add(terms, id, value);
    }

    // Apply the same two-stage status settlement as the allocator. An arts grant comes
    // out of its particular status, not out of all support from the same caster.
    internal static Dictionary<string, double> Support(EvidenceObject hit, string owner)
    {
        Dictionary<string, double> terms = [];
        var scale = hit.Get("_support_ratio") is EvidenceReal ratio ? ratio.Value : 1;
        if (hit.Get("_skill_gains") is EvidenceObject gains && gains.Get(owner) is EvidenceObject entries)
            foreach (var id in entries.Fields.Keys) Add(terms, id, Number(entries, id) * scale);
        if (hit.Get("status_arts") is EvidenceArray statuses)
            foreach (var status in statuses.Items.OfType<EvidenceObject>())
            {
                var key = Text(status, "event_key");
                if (Text(status, "provider") == owner) Debit(terms, key, Number(status, "arts_credit") * scale * scale);
                if (status.Get("sources") is not EvidenceArray sources) continue;
                foreach (var source in sources.Items.OfType<EvidenceObject>())
                    if (Text(source, "character_key") == owner)
                    {
                        var share = Number(source, "value") * scale * scale;
                        var remainder = share;
                        if (source.Get("origins") is EvidenceObject origins && Number(source, "points") is > 0 and var points)
                            foreach (var id in origins.Fields.Keys)
                            {
                                var part = share * (Number(origins, id) / points);
                                Add(terms, id, part);
                                remainder -= part;
                            }
                        if (remainder > 1e-8) Add(terms, Id(key, "", "status_arts"), remainder);
                    }
            }
        return terms;
    }

    internal static void Debit(Dictionary<string, double> terms, string effect, double amount)
    {
        if (amount <= 0 || effect.Length == 0) return;
        var prefix = effect + "|";
        foreach (var id in terms.Keys)
        {
            if (!id.StartsWith(prefix, StringComparison.Ordinal) || id.EndsWith("|status_arts|", StringComparison.Ordinal)) continue;
            var used = Math.Min(amount, terms[id]);
            terms[id] -= used;
            amount -= used;
            if (amount <= 0) return;
        }
    }
}
