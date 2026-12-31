using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Catalog;

namespace EndfieldLogs.Runtime.History;

public enum ItemCategory { Weapon, Equipment, Suit }

public sealed record ItemContributionRow(ItemCategory Category, string Name, double Direct, double Support, double Fraction)
{
    public double Total => Direct + Support;
}

// Both views use the active ledger. Never rebuild effects from gear descriptions
// or try to distribute an unobserved residual among the equipped pieces.
public sealed class ItemContributionDetails(EvidenceObject snapshot, ResourceFiles? resources = null)
{
    private readonly ItemEffectCatalog? catalog = resources == null ? null : new(resources);
    private readonly Dictionary<string, ItemContributionLabels> names = new(StringComparer.Ordinal);

    public IReadOnlyList<ItemContributionRow> ForOperator(int slot)
    {
        if (snapshot.Get("participants") is not EvidenceArray players ||
            (uint)slot >= (uint)players.Items.Count || players.Items[slot] is not EvidenceObject player ||
            player.Get("character_key") is not EvidenceText key || BattleEvidence.Sources(player) is not { } sources)
            return [];
        return Build(key.Value, sources);
    }

    public IReadOnlyList<ItemContributionRow> ForShare(ContributionShare share) =>
        share.Sources is { } sources ? Build(share.Key, sources) : [];

    private IReadOnlyList<ItemContributionRow> Build(string key, RDamageSources sources)
    {
        // Timeline credits round value to four decimals for display. Terms and
        // pools retain full precision, so derive the denominator from the pools too.
        var amount = sources.Attacker + sources.Support + (sources.Resource ?? 0);
        var items = sources.Items;
        if (!(amount > 0) || items.Direct.Total + items.Support.Total <= 0) return [];
        if (!names.TryGetValue(key, out var labels))
            names[key] = labels = ItemContributionLabels.Find(snapshot, key);
        Dictionary<(ItemCategory Category, string Name), (double Direct, double Support)> rows = [];
        Add(items.Direct, true);
        Add(items.Support, false);
        return rows.OrderBy(x => x.Key.Category)
            .ThenByDescending(x => x.Value.Direct + x.Value.Support).ThenBy(x => x.Key.Name, StringComparer.Ordinal)
            .Select(x => new ItemContributionRow(x.Key.Category, x.Key.Name, x.Value.Direct, x.Value.Support,
                (x.Value.Direct + x.Value.Support) / amount)).ToArray();

        void Add(ItemAmounts values, bool direct)
        {
            AddGroup(ItemCategory.Weapon, values.Weapon);
            AddGroup(ItemCategory.Equipment, values.Equipment);
            AddGroup(ItemCategory.Suit, values.Suit);

            void AddGroup(ItemCategory category, double total)
            {
                if (!(total > 0) || !double.IsFinite(total)) return;
                var terms = values.Terms.Where(pair => Category(pair.Key) == category && pair.Value > 0).ToArray();
                var remainder = total - terms.Sum(p => p.Value);
                var tolerance = Math.Max(1, total) * 1e-10;
                if (remainder < -tolerance || terms.Length == 0)
                {
                    Collect(labels.Unresolved(category), total);
                    return;
                }
                foreach (var (term, value) in terms)
                    Collect(labels.Name(term, catalog), value);
                if (remainder > tolerance) Collect(labels.Unresolved(category), remainder);

                void Collect(string name, double value)
                {
                    var entry = (category, name);
                    var prior = rows.GetValueOrDefault(entry);
                    rows[entry] = (prior.Direct + (direct ? value : 0), prior.Support + (direct ? 0 : value));
                }
            }
        }
    }

    private static ItemCategory Category(ItemTerm term) => term.Component switch
    {
        ItemComponent.Equipment => ItemCategory.Equipment,
        ItemComponent.Suit or ItemComponent.SuitTrigger => ItemCategory.Suit,
        _ => ItemCategory.Weapon
    };
}
