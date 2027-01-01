using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;

namespace EndfieldLogs.Core.Allocation;

/// <summary>按来源拆分同一干员的最终份额。总额仍由原分配器决定。</summary>
public readonly record struct RDamageSources(double Attacker, double Support, double? Resource = null)
{
    public ItemAttribution Items { get; init; }
    public EvidenceObject Export()
    {
        Dictionary<string, EvidenceValue> fields = new(3)
        {
            ["attacker"] = new EvidenceReal(Attacker), ["support"] = new EvidenceReal(Support)
        };
        if (Resource is { } amount) fields["resource"] = new EvidenceReal(amount);
        if (Items.Direct.Total + Items.Support.Total > 0) fields["items"] = Items.Export();
        return new(fields);
    }
}

internal sealed class ContributionSources
{
    private static readonly EvidenceObject NoWeights = new(new Dictionary<string, EvidenceValue>());
    private readonly Dictionary<string, double> direct;
    private readonly Dictionary<string, double>? resources;
    private readonly Dictionary<(int Hit, string Owner), double>? perHit;
    private Dictionary<(int Hit, string Owner), Dictionary<string, double>>? resourceTerms, resourceWeights, supportDeductions;
    private readonly IReadOnlyList<ReportHitInput> hits;
    private readonly Dictionary<string, ItemAttribution> items;
    private static double Support(EvidenceObject hit) =>
        Resources.ResourceRules.Number(hit, "_arts_support") + Resources.ResourceRules.Number(hit, "_self_support");

    internal static void AddItems(Dictionary<string, ItemAttribution> totals, EvidenceObject hit,
        List<(string Key, ItemAttribution? Before)>? undo = null)
    {
        if (hit.Get("_items") is not EvidenceObject rows) return;
        foreach (var (key, value) in rows.Fields)
        {
            var item = ItemAttribution.Read(value);
            var found = totals.TryGetValue(key, out var before);
            undo?.Add((key, found ? before : null));
            totals[key] = before + item;
        }
    }

    private readonly Dictionary<int, double>? supportPaid;
    private Dictionary<(int Hit, string Owner), ItemAmounts>? statusItemsPaid;

    // Fork only the actor totals. Self-credits change the breakdown even when no damage changes owners.
    internal ContributionSources WithResources(bool summary) => new(hits, true, summary, direct, items);
    internal bool TracksTerms => perHit != null;
    internal IEnumerable<int> ResourceHits => perHit?.Keys.Select(key => key.Hit).Distinct() ?? [];

    internal ContributionSources(IReadOnlyList<ReportHitInput> hits, bool experimental, bool summary = false,
        IReadOnlyDictionary<string, double>? cachedDirect = null, IReadOnlyDictionary<string, ItemAttribution>? cachedItems = null)
    {
        this.hits = hits;
        items = cachedItems == null ? new(StringComparer.Ordinal) : new(cachedItems, StringComparer.Ordinal);
        if (experimental)
        {
            resources = new(StringComparer.Ordinal);
            if (!summary) { perHit = []; supportPaid = []; }
        }
        if (cachedDirect != null) { direct = new(cachedDirect, StringComparer.Ordinal); return; }
        direct = new(StringComparer.Ordinal);
        for (var i = 0; i < hits.Count; i++)
        {
            var hit = hits[i].Evidence;
            AddItems(items, hit);
            if (hit.Get("character_key") is EvidenceText actor &&
                hit.Get("rdps_contributions") is EvidenceObject shares && shares.Fields.TryGetValue(actor.Value, out var amount))
                direct[actor.Value] = direct.GetValueOrDefault(actor.Value) + DirectAmount(hit, amount);
        }
    }

    // Summary checkpoints own only actor totals. They neither pin projected hits
    // nor share mutable dictionaries with a previously delivered view.
    internal ContributionSources Plus(ContributionSources? next = null)
    {
        var sum = new ContributionSources([], resources != null, true, direct, items);
        if (resources != null)
            foreach (var (actor, value) in resources) sum.resources![actor] = value;
        if (next is null) return sum;
        foreach (var (actor, value) in next.direct) sum.direct[actor] = sum.direct.GetValueOrDefault(actor) + value;
        foreach (var (actor, value) in next.items) sum.items[actor] = sum.items.GetValueOrDefault(actor) + value;
        if (next.resources != null)
            foreach (var (actor, value) in next.resources)
                sum.resources![actor] = sum.resources!.GetValueOrDefault(actor) + value;
        return sum;
    }

    internal static double DirectAmount(EvidenceObject hit, EvidenceValue amount) =>
        EffectIdentity.Float(amount) - Support(hit);

    // 仅在整击通过校验后调用。来自拐区的转移不扣伤害者区，自己提供的资源也有来源。
    internal void Record(int index, string actor, string payer, string owner, double credit, bool fromSupport = false, ItemAmounts paid = default, string endpoint = "", double units = 0,
        string settlement = "", IReadOnlyDictionary<string, double>? skillAmounts = null,
        IReadOnlyDictionary<string, double>? skillUnits = null)
    {
        if (resources == null) return;
        if (payer == actor && fromSupport)
        {
            if (supportPaid != null) supportPaid[index] = supportPaid.GetValueOrDefault(index) + credit;
        }
        else if (payer == actor)
        {
            direct[actor] = direct.GetValueOrDefault(actor) - credit;
            var hit = hits[index].Evidence;
            if (hit.Get("_items") is EvidenceObject rows && rows.Get(actor) is EvidenceObject row &&
                hit.Get("rdps_contributions") is EvidenceObject shares && DirectAmount(hit, shares.Get(actor)) is > 0 and var basis)
            {
                var saved = items.GetValueOrDefault(actor);
                items[actor] = saved with { Direct = saved.Direct + ItemAttribution.Read(row).Direct * (-credit / basis) };
            }
        }
        if (paid.Total > 0)
        {
            var saved = items.GetValueOrDefault(payer);
            items[payer] = saved with { Support = saved.Support + paid * -1 };
            if (perHit != null)
                (statusItemsPaid ??= [])[(index,payer)] = statusItemsPaid.GetValueOrDefault((index,payer)) + paid;
        }
        resources[owner] = resources.GetValueOrDefault(owner) + credit;
        if (perHit == null) return;
        perHit[(index, owner)] = perHit.GetValueOrDefault((index, owner)) + credit;
        if (endpoint.Length == 0) endpoint = Resources.ResourceRules.Text(hits[index].Evidence, "skill_key");
        // Debits match the original effect key. Only the displayed credit needs its instance.
        if (fromSupport || actor != payer) Add(supportDeductions ??= [], payer, endpoint, credit);
        var remaining = credit;
        if (skillAmounts != null)
            foreach (var (skill, value) in skillAmounts)
            {
                var part = Math.Min(value, remaining);
                var weight = Math.Min(skillUnits?.GetValueOrDefault(skill) ?? 0, units);
                Write(skill, part, weight);
                remaining -= part;
                units -= weight;
            }
        // A partial identification must not give the known skills the unknown remainder.
        if (skillAmounts == null || remaining > credit * 1e-12 || units > 1e-10)
            Write("", remaining, units);

        void Write(string skill, double amount, double weight)
        {
            var term = new ResourceTerm(endpoint, settlement, skill).Key;
            Add(resourceTerms ??= [], owner, term, amount);
            if (weight > 0) Add(resourceWeights ??= [], owner, term, weight);
        }

        void Add(Dictionary<(int, string), Dictionary<string, double>> ledger, string key, string term, double amount)
        {
            if (!ledger.TryGetValue((index, key), out var entries)) ledger[(index, key)] = entries = [];
            SkillGains.Add(entries, term, amount);
        }
    }

    internal void AttachTerms(Dictionary<string, EvidenceValue> fields, int index, string owner, RDamageSources amounts)
    {
        var hit = hits[index].Evidence;
        if (amounts.Support > 0 && hit.Get("status_arts") is not EvidenceArray &&
            hit.Get("_support_ratio") is EvidenceNull && supportDeductions?.ContainsKey((index, owner)) != true &&
            hit.Get("_skill_gains") is EvidenceObject raw && raw.Get(owner) is EvidenceObject unchanged)
            fields["support_terms"] = unchanged;
        else if (amounts.Support > 0)
        {
            var terms = SkillGains.Support(hit, owner);
            if (supportDeductions?.TryGetValue((index, owner), out var deductions) == true)
                foreach (var (key, debit) in deductions) SkillGains.Debit(terms, key, debit);
            if (terms.Count > 0) fields["support_terms"] = SkillGains.Export(terms);
        }
        if (amounts.Resource > 0 && resourceTerms?.TryGetValue((index, owner), out var resource) == true)
        {
            fields["resource_terms"] = SkillGains.Export(resource);
            // Empty means a later hit of an already counted spend. Older reports lack this field.
            fields["resource_weights"] = resourceWeights?.TryGetValue((index, owner), out var weights) == true
                ? SkillGains.Export(weights) : NoWeights;
        }
    }

    internal RDamageSources Total(string key, double total)
    {
        var resource = resources?.GetValueOrDefault(key);
        var remaining = Math.Max(0, total - (resource ?? 0));
        var attacker = Math.Clamp(direct.GetValueOrDefault(key), 0, remaining);
        return new(attacker, remaining - attacker, resource) { Items = items.GetValueOrDefault(key).Within(attacker, remaining - attacker) };
    }

    internal RDamageSources Hit(int index, string actor, string owner, double total)
    {
        var resource = perHit?.GetValueOrDefault((index, owner));
        var ordinary = Math.Max(0, total - (resource ?? 0));
        var hit = hits[index].Evidence;
        var support = actor == owner ? Math.Clamp(Support(hit) - (supportPaid?.GetValueOrDefault(index) ?? 0), 0, ordinary) : ordinary;
        var item = hit.Get("_items") is EvidenceObject rows ? ItemAttribution.Read(rows.Get(owner)) : default;
        if (statusItemsPaid?.TryGetValue((index,owner), out var paid) == true)
            item = item with { Support = item.Support + paid * -1 };
        var attacker = ordinary - support;
        if (item.Direct.Total > 0 && hit.Get("rdps_contributions") is EvidenceObject shares &&
            DirectAmount(hit, shares.Get(owner)) is > 0 and var basis)
            item = item with { Direct = item.Direct * Math.Min(1, attacker / basis) };
        return new(attacker, support, resource) { Items = item.Within(attacker, support) };
    }
}
