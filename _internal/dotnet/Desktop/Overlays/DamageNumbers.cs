using System.Globalization;

namespace EndfieldLogs.Desktop.Overlays;

/// <summary>Short labels only. Tooltips and calculations retain the original numbers.</summary>
internal static class DamageNumbers
{
    internal const string AmountSample = "8,888,888", RateSample = "100.0%";

    internal static string Amount(double? value, bool perSecond = false)
    {
        if (value is not { } number || !double.IsFinite(number)) return "—";
        if (number == 0) return perSecond ? "0.0" : "0";
        var culture = CultureInfo.InvariantCulture;
        var full = number.ToString(perSecond ? "N1" : "N0", culture);
        if (full.Length <= AmountSample.Length) return full;

        // Reserve two decimals in compact notation. 1,000 M rolls over to 1 B.
        var scaled = number;
        foreach (var unit in "KMB")
        {
            scaled /= 1_000;
            if (unit == 'M' && Math.Round(Math.Abs(scaled), 2) >= 1_000) continue;
            var shortValue = scaled.ToString("N2", culture);
            if (shortValue.Length < AmountSample.Length) return shortValue + unit;
        }
        var billions = scaled.ToString("N0", culture) + "B";
        return billions.Length <= AmountSample.Length ? billions : number.ToString("0.#E+0", culture);
    }

    internal static string Percent(double? fraction)
    {
        if (fraction is not { } value || !double.IsFinite(value)) return "—";
        var percent = value * 100;
        if (percent is > 0 and < .05) return "<0.1%";
        return percent.ToString("F1", CultureInfo.InvariantCulture) + "%";
    }
}
