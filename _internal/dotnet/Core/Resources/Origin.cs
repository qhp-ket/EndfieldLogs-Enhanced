using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Resources;

internal readonly record struct ResourceLayer(string Actor, string Skill);

// Empty slots are observations with no reliable owner. Never renormalize them away.
internal sealed record Origin(string[] Owners, double Fraction = 1, double Until = double.PositiveInfinity,
    double Cap = double.PositiveInfinity, double BaseUntil = 0, double BaseFraction = 0)
{
    // Weights represent generated resources only. Conversion never includes the eventual payout.
    internal IReadOnlyDictionary<string, double>? Weights { get; init; }
    // The settlement unit is the stock spent at this endpoint. Its incoming
    // votes (including converter votes) only determine how those units split.
    internal int Units { get; init; } = Owners.Length;
    internal object? SpendId { get; init; }
    // Some hits read several already spent batches, e.g. overlapping talent stacks.
    internal Origin?[]? Spends { get; init; }

    // Layer order matters until consumption. After a conversion only the weighted
    // distribution matters. Missing skills retain their share under the original actor.
    private string[]? layerSkills;
    private Dictionary<ResourceLayer, double>? mixedSkills;
    internal bool HasSkills => layerSkills != null || mixedSkills != null;
    internal static string SkillOf(EvidenceObject row) =>
        row.Get("_origin_skill") is EvidenceText named ? named.Value : ResourceRules.Text(row, "source_skill_key");

    internal static Origin Single(ResourceLayer layer) =>
        new([layer.Actor]) { layerSkills = string.IsNullOrEmpty(layer.Skill) ? null : [layer.Skill] };

    internal static Origin From(IReadOnlyList<ResourceLayer> layers, int? count = null)
    {
        var owners = new string[count ?? layers.Count];
        string[]? skills = null;
        for (int i = 0; i < layers.Count; i++)
        {
            owners[i] = layers[i].Actor;
            if (!string.IsNullOrEmpty(layers[i].Skill)) (skills ??= new string[owners.Length])[i] = layers[i].Skill;
        }
        Array.Fill(owners, "", layers.Count, owners.Length - layers.Count);
        return new(owners) { layerSkills = skills };
    }

    internal ResourceLayer Layer(int i) => new(Owners[i], layerSkills?[i] ?? "");

    internal Origin Append(Origin tail)
    {
        var result = new Origin([.. Owners, .. tail.Owners]);
        if (layerSkills != null || tail.layerSkills != null)
        {
            result.layerSkills = new string[result.Owners.Length];
            layerSkills?.CopyTo(result.layerSkills, 0);
            tail.layerSkills?.CopyTo(result.layerSkills, Owners.Length);
        }
        return result;
    }

    internal IEnumerable<KeyValuePair<ResourceLayer, double>> SkillShares()
    {
        if (mixedSkills != null)
        {
            foreach (var entry in mixedSkills) yield return entry;
        }
        else if (layerSkills != null)
            for (int i = 0; i < Owners.Length; i++)
                if (!string.IsNullOrEmpty(layerSkills[i])) yield return new(Layer(i), 1d / Owners.Length);
    }

    internal IEnumerable<KeyValuePair<string,double>> Shares()
    {
        if (Weights != null) return Weights;
        return Owners.GroupBy(x => x).Select(g => new KeyValuePair<string,double>(g.Key, (double)g.Count() / Owners.Length));
    }

    internal static Origin Mix(params (Origin? Source, double Weight)[] parts)
    {
        Dictionary<string,double> weights = [];
        Dictionary<ResourceLayer,double>? skills = null;
        foreach (var (source, weight) in parts)
        {
            if (source == null || weight <= 0) continue;
            foreach (var (key, share) in source.Shares())
                weights[key] = weights.GetValueOrDefault(key) + share * weight;
            if (source.HasSkills)
                foreach (var (layer, share) in source.SkillShares())
                {
                    skills ??= [];
                    skills[layer] = skills.GetValueOrDefault(layer) + share * weight;
                }
        }
        return new([]) { Weights = weights, Units = 1, mixedSkills = skills };
    }

    internal static Origin Pool(IEnumerable<Origin> items, int count) =>
        Mix(items.Take(count).Select(item => ((Origin?)item, 1d / count)).ToArray()) with { Units = count };

    // Reserve one whole rank of the observed output. All inputs still vote
    // inside the conversion, even when the rank cap limits its actual gain.
    internal static Origin WithIndependentLevel(Origin? converted, int rank, Origin? independent) =>
        Mix((converted, (rank - 1d) / rank), (independent, 1d / rank)) with { Units = rank };
}
