using System.Text.Json;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Runtime.Vision;

public sealed record UltimateRule(string Key, string Name, string Element, double BaseCost, int? Potential, double Multiplier)
{
    public double? Cost(int? rank) => Potential is null ? BaseCost : rank is null ? null :
        Math.Round(BaseCost * (rank >= Potential ? Multiplier : 1), 3);
}

public static class UltimateRules
{
    private static readonly Lazy<Dictionary<string, UltimateRule>> Rules = new(Load);
    public static IEnumerable<UltimateRule> Operators => Rules.Value.Values;
    public static UltimateRule? Find(string key) => key.Length == 0 ? null : Rules.Value.GetValueOrDefault(key);

    private static Dictionary<string, UltimateRule> Load()
    {
        using var stream = typeof(UltimateRules).Assembly.GetManifestResourceStream("EndfieldLogs.UltimateRules.json")
            ?? throw new InvalidDataException("缺少终结技消耗表");
        using var json = JsonDocument.Parse(stream);
        Dictionary<string, UltimateRule> result = new(StringComparer.Ordinal);
        foreach (var row in json.RootElement.GetProperty("operators").EnumerateObject())
        {
            var fields = row.Value;
            result.Add(row.Name, new(row.Name, TimelineSkills.CharacterName(row.Name),
                fields.GetProperty("element").GetString()!, fields.GetProperty("cost").GetDouble(),
                fields.TryGetProperty("potential", out var rank) ? rank.GetInt32() : null,
                fields.TryGetProperty("multiplier", out var factor) ? factor.GetDouble() : 1));
        }
        return result;
    }
}
