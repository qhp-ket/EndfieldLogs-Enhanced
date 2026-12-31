using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Effects;

namespace EndfieldLogs.Core.Reporting;

// AKEData 1.7.2@13078852-8. This table only subdivides an already accepted effect.
// No new effect, stack, recipient or multiplier is synthesized from skill data.
internal static class AbilityEffects
{
    internal const string Arclight = "chr_0007_ikut", Xaihi = "chr_0011_seraph", Jue = "chr_0032_lizhiyan",
        Lino = "chr_0035_liino", Mimino = MiminoEffects.Character;

    private readonly record struct Scale(double Fixed, double PerPoint, double Cap = double.PositiveInfinity)
    {
        public double Rate(double stat) => Fixed + Math.Min(PerPoint * Math.Max(0, stat), Cap);
        public Scale Boost(double k) => new(Fixed * k, PerPoint * k, Cap * k);
    }

    private static readonly Scale[] ArclightTalent = [new(0, .0005), new(0, .0008)];
    private static readonly Scale[] XaihiUltimate =
    [
        new(.11, .00014, .30), new(.12, .00015, .30), new(.13, .00016, .30), new(.14, .00018, .30),
        new(.15, .00019, .30), new(.16, .00020, .30), new(.17, .00022, .30), new(.18, .00023, .30),
        new(.19, .00024, .30), new(.21, .00026, .30), new(.22, .00028, .30), new(.24, .00030, .36)
    ];
    private static readonly Scale[] LinoUltimate =
    [
        new(0, .00018, .40), new(0, .00020, .40), new(0, .00021, .40), new(0, .00023, .40),
        new(0, .00025, .45), new(0, .00027, .45), new(0, .00028, .45), new(0, .00030, .45),
        new(0, .00032, .45), new(0, .00034, .50), new(0, .00037, .55), new(0, .00040, .60)
    ];
    private static readonly Scale[] MiminoUltimate =
        [new(.07, .0002, .12), new(.08, .0002, .12), new(.09, .0002, .12), new(.095, .0002, .12), new(.10, .0002, .12)];
    private static readonly Scale[] JueCombo =
        [new(.04, .000125, .07), new(.04, .000125, .075), new(.04, .000125, .08)];
    private static readonly Scale[] JueUltimate = [new(0, .0002, .128)];

    internal static int Attribute(string? actor) => actor switch
    {
        Arclight or Xaihi => 41,
        Jue or Lino or Mimino => 42,
        _ => 0
    };

    internal static string? Zone(string actor, string key) => (actor, key) switch
    {
        (Arclight, "buff_chr_0007_ikut_atk_buff_talent") => "dmg_inc",
        (Xaihi, "buff_common_affixes_enhance_crystal" or "buff_common_affixes_enhance_natural") => "amp",
        (Lino, "buff_common_affixes_enhance_pulse" or "buff_common_affixes_enhance_natural") => "amp",
        (Jue, "buff_common_affixes_vulnerable_natural" or "buff_common_affixes_vulnerable_crystal") => "fragile",
        (Mimino, MiminoEffects.Vulnerability) => "fragile",
        _ => null
    };

    // A child can carry only the final rate. Require the panel and a reviewed
    // formula to reproduce it. Ambiguous ranks are safe only if their deltas agree.
    internal static ItemAmounts Fraction(string actor, double value, ItemAmounts points, double rate, int? potential)
    {
        if (!(points.Total > 0 && value >= points.Total && rate > 0) || !double.IsFinite(value) || !double.IsFinite(rate))
            return default;
        double? delta = null;
        var conflict = false;
        void Match(Scale[] scales, int threshold, double boost = 1, double fixedBonus = 0)
        {
            foreach (var scale in scales)
            {
                if (potential is null || potential < threshold) Compare(scale);
                if (potential is null || potential >= threshold)
                    Compare((scale with { Fixed = scale.Fixed + fixedBonus }).Boost(boost));
            }
        }
        void Compare(Scale scale)
        {
            var observed = scale.Rate(value);
            if (Math.Abs(rate - observed) > .000002) return;
            var gain = observed - scale.Rate(value - points.Total);
            if (delta is { } other && Math.Abs(gain - other) > .000002) conflict = true;
            delta = gain;
        }
        switch (actor)
        {
            case Arclight: Match(ArclightTalent, 3, 1.3); break;
            case Xaihi: Match(XaihiUltimate, 5, 1.1); break;
            case Lino: Match(LinoUltimate, 5, 1.2); break;
            case Mimino: Match(MiminoUltimate, 5, 1.1); break;
            case Jue:
                Match(JueCombo, 1, fixedBonus: .06);
                Match(JueUltimate, 5, fixedBonus: .07);
                break;
        }
        return !conflict && delta is > 0 ? points * (Math.Min(1, delta.Value / rate) / points.Total) : default;
    }
}
