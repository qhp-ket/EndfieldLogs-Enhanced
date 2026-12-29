using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;

namespace EndfieldLogs.Core.Allocation;

/// <summary>按来源拆分同一干员的最终份额。总额仍由原分配器决定。</summary>
public readonly record struct RDamageSources(double Attacker, double Support, double? Resource = null)
{
    public EvidenceObject Export()
    {
        Dictionary<string, EvidenceValue> fields = new(3)
        {
            ["attacker"] = new EvidenceReal(Attacker), ["support"] = new EvidenceReal(Support)
        };
        if (Resource is { } amount) fields["resource"] = new EvidenceReal(amount);
        return new(fields);
    }
}

internal sealed class ContributionSources
{
    private readonly Dictionary<string, double> direct;
    private readonly Dictionary<string, double>? resources;
    private readonly Dictionary<(int Hit, string Owner), double>? perHit;

    // Fork only the actor totals. Self-credits change the breakdown even when no damage changes owners.
    internal ContributionSources WithResources(bool summary) => new([], true, summary, direct);
    internal IEnumerable<int> ResourceHits => perHit?.Keys.Select(key => key.Hit).Distinct() ?? [];

    internal ContributionSources(IReadOnlyList<ReportHitInput> hits, bool experimental, bool summary = false,
        IReadOnlyDictionary<string, double>? cachedDirect = null)
    {
        if (experimental)
        {
            resources = new(StringComparer.Ordinal);
            if (!summary) perHit = [];
        }
        if (cachedDirect != null) { direct = new(cachedDirect, StringComparer.Ordinal); return; }
        direct = new(StringComparer.Ordinal);
        foreach (var input in hits)
        {
            var hit = input.Evidence;
            if (hit.Get("character_key") is EvidenceText actor &&
                hit.Get("rdps_contributions") is EvidenceObject shares && shares.Fields.TryGetValue(actor.Value, out var amount))
                direct[actor.Value] = direct.GetValueOrDefault(actor.Value) + EffectIdentity.Float(amount);
        }
    }

    // 仅在整击通过校验后调用。来自拐区的转移不扣伤害者区，自己提供的资源也有来源。
    internal void Record(int index, string actor, string payer, string owner, double credit)
    {
        if (resources == null) return;
        if (payer == actor) direct[actor] = direct.GetValueOrDefault(actor) - credit;
        resources[owner] = resources.GetValueOrDefault(owner) + credit;
        if (perHit != null) perHit[(index, owner)] = perHit.GetValueOrDefault((index, owner)) + credit;
    }

    internal RDamageSources Total(string key, double total)
    {
        var resource = resources?.GetValueOrDefault(key);
        var remaining = Math.Max(0, total - (resource ?? 0));
        var attacker = Math.Clamp(direct.GetValueOrDefault(key), 0, remaining);
        return new(attacker, remaining - attacker, resource);
    }

    internal RDamageSources Hit(int index, string actor, string owner, double total)
    {
        var resource = perHit?.GetValueOrDefault((index, owner));
        var ordinary = Math.Max(0, total - (resource ?? 0));
        return actor == owner ? new(ordinary, 0, resource) : new(0, ordinary, resource);
    }
}
