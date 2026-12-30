using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Resources;

namespace EndfieldLogs.Core.Reporting;

// A live batch owns one immutable ordinary ledger. Only the latest requested overlay totals are retained.
internal sealed record ResourceEvidence(DamageShareResult Ordinary, ContributionSources Sources,
    IReadOnlyList<EvidenceObject> Records, IReadOnlyList<EvidenceObject> Signals, ResourceStamp[]? Stamps = null)
{
    private (ResourceWeights Weights, AlternateContributions Result)? latest;
    internal ResourceWeights? SummaryWeights => latest?.Weights;

    internal AlternateContributions Summary(ResourceWeights weights)
    {
        if (latest is { } previous && previous.Weights == weights) return previous.Result;
        var result = Calculate(weights, summary: true);
        latest = (weights, result);
        return result;
    }

    internal AlternateContributions Calculate(ResourceWeights weights, bool summary = false)
    {
        var other = Sources.WithResources(summary);
        var adjusted = ResourceAllocation.Apply(Ordinary, Records, Signals, weights, other, totalsOnly: summary, stamps: Stamps);
        return new(adjusted.Totals, other, other.ResourceHits.ToDictionary(index => index,
            index => (EvidenceObject)adjusted.Hits[index].Evidence.Get("rdps_contributions")));
    }
}

// Share all hit evidence. Keep the experimental breakdown only for the hits that actually used a resource.
internal sealed record AlternateContributions(IReadOnlyDictionary<string, double> Totals, ContributionSources Sources,
    IReadOnlyDictionary<int, EvidenceObject> ChangedHits)
{
    internal EvidenceObject Attach(EvidenceObject snapshot)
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
            ["resource_participants"] = new EvidenceArray(actors),
        });
    }
}
