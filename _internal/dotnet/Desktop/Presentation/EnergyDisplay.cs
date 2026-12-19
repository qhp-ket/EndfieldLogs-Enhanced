using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed record EnergyTotals(double Spent, double Recovered, double Refunded, double HeavyExecution)
{
    public double Net => Math.Round(Spent - Recovered - Refunded, 6);
    public double? Efficiency(double? damage) => Net != 0 && damage / Net is { } value && double.IsFinite(value) ? value : null;

    public static EnergyTotals? Read(EvidenceObject player)
    {
        if (player.Get("energy") is not EvidenceObject energy) return null;
        double Bars(string field) => EvidenceView.Number(energy.Get(field)) is { } points && double.IsFinite(points) && points > 0
            ? points / 100 : 0;
        return new(Bars("spent"), Bars("recovered"), Bars("refunded"), Bars("heavy_execution"));
    }

    public string Details => $"技力消耗 {Spent:0.##} 格　返还 {Refunded:0.##} 格　恢复 {Recovered:0.##} 格\n净消耗 {Net:0.##} 格";
}

internal static class EnergyDisplay
{
    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    internal static readonly Brush Spent = Brush("#DC7869"), Refunded = Brush("#E5AD46"), Recovered = Brush("#38B58B"), HeavyExecution = Brush("#9C82DE");
    internal static Brush Kind(string kind) => kind switch { "spent" => Spent, "refunded" => Refunded, "heavy_execution" => HeavyExecution, _ => Recovered };
    internal static string Label(string kind) => kind switch { "spent" => "消耗", "refunded" => "返还", "heavy_execution" => "重击／处决", _ => "恢复" };
    private static readonly Brush[] roles = new[] {"#4286AD", "#65A177", "#B58C4E", "#AA6E9C", "#7D85B5", "#B46B62" }.Select(Brush).ToArray();
    internal static Brush Character(int index) => index < 0 ? Brushes.Gray : roles[index % roles.Length];
}
