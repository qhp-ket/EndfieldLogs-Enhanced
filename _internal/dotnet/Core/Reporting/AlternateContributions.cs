using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Resources;

namespace EndfieldLogs.Core.Reporting;

// A live batch owns one immutable ordinary ledger. Retain at most one set of totals per requested view.
internal sealed record ResourceEvidence(DamageShareResult Ordinary, ContributionSources Sources,
    IReadOnlyList<EvidenceObject> Records, IReadOnlyList<EvidenceObject> Signals, IReadOnlyList<ResourceStamp>? Stamps = null)
{
    private DamageShareResult? selfLedger;
    private readonly Dictionary<AttributionViews, (ResourceWeights Weights, AlternateContributions Result)> summaries = [];

    // Settlement can outlive the ingestion engine. Keep the totals, but never
    // retain checkpoints or a second self ledger just to switch a finished view.
    internal EvidenceObject ProjectSummaries(EvidenceObject snapshot, ResourceWeights weights)
    {
        var policies = weights.Requested().ToArray();
        var missing = AttributionViews.Ordinary;
        foreach (var policy in policies)
            if (!summaries.TryGetValue(policy.Views, out var cached) || cached.Weights != policy)
                missing |= policy.Views;
        var demand = weights with { Views = missing };
        LiveAlternateCache? shared = missing == AttributionViews.Ordinary ? null : new();
        foreach (var policy in policies)
            snapshot = Summary(policy, out _, shared, demand).Attach(snapshot, policy.Views);
        return snapshot;
    }

    internal AlternateContributions Summary(ResourceWeights weights, out bool calculated,
        LiveAlternateCache? live = null, ResourceWeights? demand = null)
    {
        calculated = !summaries.TryGetValue(weights.Views, out var previous) || previous.Weights != weights;
        if (!calculated) return previous.Result!;
        var result = live == null ? Calculate(weights, summary: true) : live.Summary(this, demand!, weights.Views);
        summaries[weights.Views] = (weights, result);
        return result;
    }

    internal AlternateContributions Calculate(ResourceWeights weights, bool summary = false)
    {
        var resources = weights.Views.UsesResources();
        var root = weights.Views.UsesSelf() ? (selfLedger ??= SelfBuffAllocation.Apply(Ordinary)) : Ordinary;
        var baseline = weights.Views.UsesSupport() ? SupportAllocation.Apply(root, weights.DirectPercent, resources) : root;
        var other = ReferenceEquals(baseline, Ordinary) && resources ? Sources.WithResources(summary) :
            new ContributionSources(baseline.Hits, resources, summary);
        var adjusted = resources ? ResourceAllocation.Apply(baseline, Records, Signals, weights, other,
            totalsOnly: summary, stamps: Stamps) : baseline;
        if (summary) return new(adjusted.Totals, other, new Dictionary<int, EvidenceObject>());
        IEnumerable<int> changed = other.ResourceHits;
        if (!ReferenceEquals(baseline, Ordinary))
            changed = changed.Union(Enumerable.Range(0, baseline.Hits.Count)
                .Where(index => !ReferenceEquals(baseline.Hits[index].Evidence, Ordinary.Hits[index].Evidence)));
        return new(adjusted.Totals, other, changed.ToDictionary(index => index,
            index => (EvidenceObject)adjusted.Hits[index].Evidence.Get("rdps_contributions")), ReferenceEquals(root, Ordinary) ? null : root.Hits);
    }
}

// Share all hit evidence. Keep the experimental breakdown only for the hits changed by this view.
internal sealed record AlternateContributions(IReadOnlyDictionary<string, double> Totals, ContributionSources Sources,
    IReadOnlyDictionary<int, EvidenceObject> ChangedHits, IReadOnlyList<ReportHitInput>? SelfHits = null)
{
    internal EvidenceObject Attach(EvidenceObject snapshot, AttributionViews view = AttributionViews.Resource)
    {
        if (snapshot.Get("participants") is not EvidenceArray participants ||
            snapshot.Get("battle") is not EvidenceObject battle) return snapshot;
        var seconds = EffectIdentity.Float(battle.Get("duration_ms")) / 1000d;
        List<EvidenceValue> actors = new(participants.Items.Count);
        foreach (var row in participants.Items.OfType<EvidenceObject>())
        {
            if (row.Get("character_key") is not EvidenceText key) continue;
            var total = Totals.TryGetValue(key.Value, out var credit) ? credit : EffectIdentity.Float(row.Get("total_damage"));
            var fields = new Dictionary<string, EvidenceValue>(row.Fields)
            {
                ["total_rd"] = new EvidenceReal(total),
                ["rdps"] = new EvidenceReal(seconds > .5 ? total / seconds : 0),
            };
            // Loadout-only rows have no hit evidence. Cache projection must
            // preserve that absence unless a real resource transfer reaches them.
            if (total != 0 || row.Get("rdmg_sources") is EvidenceObject)
                fields["rdmg_sources"] = Sources.Total(key.Value, total).Export();
            // The main report's largest credited hit need not be the largest under the second policy.
            fields.Remove("max_rd");
            actors.Add(new EvidenceObject(fields));
        }
        return new(new Dictionary<string, EvidenceValue>(snapshot.Fields)
        {
            [view.Participants()] = new EvidenceArray(actors),
        });
    }
}
