using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

internal enum ItemGain { None, Weapon, Equipment, Suit }

// Subsets of the two existing pools, never an additional source of damage.
// Only the full report retains terms. Use the same algebra for ledger totals,
// reallocations, resource deductions and the optional per-term evidence.
public readonly record struct ItemAmounts(double Weapon, double Equipment, double Suit)
{
    private Dictionary<ItemTerm, double>? Breakdown { get; init; }
    public IEnumerable<KeyValuePair<ItemTerm, double>> Terms => Breakdown ?? Enumerable.Empty<KeyValuePair<ItemTerm,double>>();
    internal ItemAmounts Within(double amount)
    {
        if (amount <= 0 || Total <= 0) return default;
        var valid = this with { Weapon = Math.Max(0,Weapon), Equipment = Math.Max(0,Equipment), Suit = Math.Max(0,Suit) };
        return valid.Total > amount ? valid * (amount / valid.Total) : valid;
    }
    public double Total => Weapon + Equipment + Suit;
    public static ItemAmounts operator +(ItemAmounts a, ItemAmounts b)
    {
        var parts = a.Breakdown ?? b.Breakdown;
        if (a.Breakdown != null && b.Breakdown != null)
        {
            parts = new(a.Breakdown);
            foreach (var (key, value) in b.Breakdown) parts[key] = parts.GetValueOrDefault(key) + value;
        }
        return new(a.Weapon + b.Weapon, a.Equipment + b.Equipment, a.Suit + b.Suit) { Breakdown = parts };
    }

    public static ItemAmounts operator *(ItemAmounts a, double k)
    {
        if (k == 1) return a;
        if (k == 0) return default;
        Dictionary<ItemTerm,double>? parts = null;
        if (a.Breakdown != null)
        {
            parts = new(a.Breakdown.Count);
            foreach (var (key, value) in a.Breakdown) parts[key] = value * k;
        }
        return new(a.Weapon * k, a.Equipment * k, a.Suit * k) { Breakdown = parts };
    }

    internal ItemAmounts Add(ItemGain type, double value, ItemTerm term = default)
    {
        var next = type switch
        {
            ItemGain.Weapon => this with { Weapon = Weapon + value },
            ItemGain.Equipment => this with { Equipment = Equipment + value },
            ItemGain.Suit => this with { Suit = Suit + value },
            _ => this
        };
        if (term.Component == ItemComponent.None || term.Kind != type || value == 0) return next;
        Dictionary<ItemTerm,double> parts = Breakdown == null ? new(1) : new(Breakdown);
        parts[term] = parts.GetValueOrDefault(term) + value;
        return next with { Breakdown = parts };
    }

    internal EvidenceObject Export()
    {
        Dictionary<string,EvidenceValue> row = new(Breakdown == null ? 3 : 4)
        {
            ["weapon"] = new EvidenceReal(Weapon), ["equipment"] = new EvidenceReal(Equipment), ["suit"] = new EvidenceReal(Suit)
        };
        if (Breakdown != null)
        {
            Dictionary<string,EvidenceValue> parts = new(Breakdown.Count, StringComparer.Ordinal);
            foreach (var (key, amount) in Breakdown)
                if (amount != 0) parts[key.Key] = new EvidenceReal(amount);
            if (parts.Count > 0) row["terms"] = new EvidenceObject(parts);
        }
        return new(row);
    }

    public static ItemAmounts Read(EvidenceValue value)
    {
        if (value is not EvidenceObject row) return default;
        Dictionary<ItemTerm,double>? parts = null;
        if (row.Get("terms") is EvidenceObject details)
        {
            foreach (var key in details.Fields.Keys)
            {
                var term = ItemTerm.Parse(key);
                var amount = Number(details, key);
                if (term.Component != ItemComponent.None && double.IsFinite(amount) && amount != 0)
                    (parts ??= new(details.Fields.Count))[term] = amount;
            }
        }
        return new(Number(row, "weapon"), Number(row, "equipment"), Number(row, "suit")) { Breakdown = parts };
    }
}

public readonly record struct ItemAttribution(ItemAmounts Direct, ItemAmounts Support)
{
    internal ItemAttribution Within(double direct, double support) => new(Direct.Within(direct), Support.Within(support));
    public static ItemAttribution operator +(ItemAttribution a, ItemAttribution b) =>
        new(a.Direct + b.Direct, a.Support + b.Support);

    internal EvidenceObject Export() => new(new Dictionary<string, EvidenceValue>
    {
        ["direct"] = Direct.Export(), ["support"] = Support.Export()
    });
    public static ItemAttribution Read(EvidenceValue value) => value is EvidenceObject row ?
        new(ItemAmounts.Read(row.Get("direct")), ItemAmounts.Read(row.Get("support"))) : default;

    internal static void Attach(Dictionary<string, EvidenceValue> fields, string actor, ItemAmounts personal,
        Dictionary<string, ItemAmounts> support)
    {
        StatusItems.Merge(fields, support);
        Dictionary<string, EvidenceValue>? rows = null;
        if (personal.Total > 0) (rows ??= [])[actor] = new ItemAttribution(personal, default).Export();
        foreach (var (owner, amounts) in support)
            if (amounts.Total > 0)
                (rows ??= [])[owner] = new ItemAttribution(owner == actor ? personal : default, amounts).Export();
        if (rows != null) fields["_items"] = new EvidenceObject(rows);
    }
}
