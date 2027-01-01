using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Runtime.Configuration.SettingsData;

namespace EndfieldLogs.Runtime.Endaxis;

/// <summary>保留自身增量作为分母，外部增益按乘区交给公共对数分配器。</summary>
internal sealed class AxisAllocation(AxisActor owner, IEnumerable<AxisBonus> effects)
{
    private readonly AxisBonus[] bonuses = effects.Where(b => b.Rate > 0).ToArray();
    private readonly Dictionary<string, double> factors = [];
    private readonly Dictionary<string, double> sums = [];
    private readonly Dictionary<string, IReadOnlyList<ExternalEffectContribution>> external = [];

    internal double Multiplier(double damageBonus)
    {
        double result = 1 + damageBonus;
        foreach (var zone in bonuses.GroupBy(b => b.Zone))
        {
            var basis = zone.Key == "damage" ? 1 + damageBonus : 1;
            var full = basis + zone.Sum(b => b.Rate);
            result *= full / basis;
            var providers = zone.Where(b => b.Owner != owner).ToArray();
            if (providers.Length == 0) continue;
            var sum = providers.Sum(b => b.Rate);
            factors[zone.Key] = full / (full - sum);
            sums[zone.Key] = sum;
            external[zone.Key] = providers.Select(b => new ExternalEffectContribution(b.Owner.Key, b.Rate, null)
                .WithSkillSource(b.Effect, b.Zone, b.Effect == "buff_equipsuit_combosuit_01"
                    ? new ItemTerm(ItemComponent.SuitTrigger, "dmg_inc", b.Effect) : default)).ToArray();
        }
        return result;
    }

    internal EvidenceObject[] Allocate(double damage)
    {
        var shares = LogMarginalAllocation.Allocate(owner.Key, damage, factors, external, sums, false);
        foreach (var provider in bonuses.Select(b => b.Owner).Append(owner).DistinctBy(a => a.Key))
            provider.Credit += shares.Contributions.GetValueOrDefault(provider.Key);
        owner.DirectCredit += shares.Contributions.GetValueOrDefault(owner.Key);
        return shares.Contributions.Select(p =>
        {
            var row = Make(("character_key", p.Key), ("value", p.Value),
                ("rdmg_sources", (p.Key == owner.Key ? new RDamageSources(p.Value, 0) : new RDamageSources(0, p.Value)).Export()));
            if (shares.SupportTerms(p.Key) is { } terms) ((Dictionary<string, EvidenceValue>)row.Fields)["support_terms"] = terms;
            return row;
        }).ToArray();
    }
}
