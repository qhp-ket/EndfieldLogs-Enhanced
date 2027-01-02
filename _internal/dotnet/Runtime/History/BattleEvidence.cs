using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Runtime.History;

public sealed record ContributionShare(string Key, string Name, double Value, double Percent)
{
    public RDamageSources? Sources { get; init; }
    public double? Attacker => Sources?.Attacker;
    public double? Support => Sources?.Support;
    public double? Resource => Sources?.Resource;
}
public sealed record ContributionSummary(double Damage, double? Basis, int Covered, int Hits, double Allocated, IReadOnlyList<ContributionShare> Contributions);

/// <summary>Reads canonical per-hit allocations. Missing evidence is retained as unknown.</summary>
public static class BattleEvidence
{
    private static IEnumerable<EvidenceObject> Rows(EvidenceValue value) => value is EvidenceArray array ? array.Items.OfType<EvidenceObject>() : [];
    private static string Text(EvidenceValue value) => SettingsData.Truth(value) ? PythonDisplay.String(value) : "";
    public static double? Number(EvidenceValue value) => value is EvidenceBoolean flag ? flag.Value ? 1 : 0 : SettingsData.Number(value, double.NaN) is var number && double.IsFinite(number) ? number : null;

    // Reports rank participants by damage. Keep that order as the stable fallback for missing slots.
    public static EvidenceObject[] Squad(EvidenceObject snapshot)
    {
        Dictionary<string, double> slots = [];
        foreach (var row in Rows(snapshot.Get("loadout")))
            if (Number(row.Get("slot")) is >= 0 and var slot)
                slots.TryAdd(Text(row.Get("character_key")), slot);
        return Rows(snapshot.Get("participants")).OrderBy(row =>
            slots.GetValueOrDefault(Text(row.Get("character_key")), double.MaxValue)).ToArray();
    }

    private static RDamageSources? Sources(EvidenceObject row, bool includeItems)
    {
        if (row.Get("rdmg_sources") is not EvidenceObject fields ||
            Number(fields.Get("attacker")) is not { } attacker || attacker < 0 ||
            Number(fields.Get("support")) is not { } support || support < 0) return null;
        var resource = Number(fields.Get("resource"));
        if (resource < 0 || resource == null && fields.Fields.ContainsKey("resource")) return null;
        return new(attacker, support, resource) { Items = includeItems ? ItemAttribution.Read(fields.Get("items")) : default };
    }

    public static RDamageSources? Sources(EvidenceObject row) => Sources(row, includeItems: true);

    // The wire-compatible value is rounded to four decimals. Only use a full
    // precision breakdown if it agrees with that value within its rounding unit.
    private static double Credit(double value, RDamageSources? sources)
    {
        if (sources is not { } parts) return value;
        var exact = parts.Attacker + parts.Support + parts.Resource.GetValueOrDefault();
        return Math.Abs(exact - value) <= 0.00005001 ? exact : value;
    }

    internal static double? Credit(EvidenceObject row) => Number(row.Get("value")) is { } value
        ? Credit(value, Sources(row, includeItems: false)) : null;

    public static ContributionSummary Summary(IEnumerable<EvidenceObject> events)
    {
        var damage = events.Where(row => Text(row.Get("event_type")) == "damage").ToArray();
        Dictionary<string, double> amounts = new(StringComparer.Ordinal); Dictionary<string, string> names = new(StringComparer.Ordinal); var covered = 0;
        Dictionary<string, RDamageSources?> sources = new(StringComparer.Ordinal);
        foreach (var row in damage)
        {
            var allocatedHit = false;
            foreach (var item in Rows(row.Get("rdps_contributions")))
            {
                if (!SettingsData.Truth(item.Get("character_key")) || Number(item.Get("value")) is not { } value) continue;
                allocatedHit = true;
                var key = Text(item.Get("character_key"));
                var next = Sources(item);
                amounts[key] = amounts.GetValueOrDefault(key) + Credit(value, next);
                if (!sources.TryGetValue(key, out var previous)) sources[key] = next;
                else if (previous is { } a && next is { } b)
                {
                    // Unchanged hits reuse ordinary rows, which omit the resource field.
                    double? resource = a.Resource == null && b.Resource == null ? null
                        : a.Resource.GetValueOrDefault() + b.Resource.GetValueOrDefault();
                    sources[key] = new(a.Attacker + b.Attacker, a.Support + b.Support, resource) { Items = a.Items + b.Items };
                }
                else sources[key] = null;
                names[key] = TimelineSkills.CharacterName(key, Text(item.Get("character_name")));
            }
            if (allocatedHit) covered++;
        }
        var allocated = amounts.Values.Sum(); var basis = damage.Select(row => Number(row.Get("rdps_basis_value"))).ToArray();
        return new(damage.Sum(row => Number(row.Get("value")) ?? 0), basis.All(value => value is not null) ? basis.Sum(value => value!.Value) : null,
            covered, damage.Length, allocated, amounts.OrderByDescending(pair => pair.Value).Select(pair => new ContributionShare(pair.Key, names[pair.Key], pair.Value, allocated != 0 ? 100 * pair.Value / allocated : 0)
                { Sources = sources[pair.Key] }).ToArray());
    }
}
