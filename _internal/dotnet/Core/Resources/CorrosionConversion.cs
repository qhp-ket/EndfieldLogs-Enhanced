using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Ardelia consumes corrosion to apply two vulnerabilities. Only a matching
// child's actual support credit is eligible; neither the charge nor the wrapper is.
internal sealed class CorrosionConversion(ResourceClock clock = default)
{
    internal const string Actor = "chr_0025_ardelia", Skill = Actor + "_normal_skill",
        Wrapper = "buff_" + Skill + "_vulnerable", Alias = "buff_" + Skill + "_fragile",
        Physical = "buff_common_affixes_vulnerable_physical", Spell = "buff_common_affixes_vulnerable_spell";

    // AKEData 1.7.2, rate_vul_base at skill levels 1–12. Potential 1 adds 0.08.
    private static readonly double[] BaseRates = [.12, .12, .12, .13, .13, .13, .14, .14, .16, .17, .18, .2];
    private (double End, Origin Source)? available;
    private (double Time, double Rate, Origin Source)? spent;
    private int physical, spell;
    private double basis;

    internal void Register(double end, string creator, Origin? layers, ResourceWeights weights, Origin? direct = null, string skill = "")
    {
        // Innate corrosion and an extension that outlived the ordinary status
        // both have one independent supplier.
        var source = direct ?? (layers != null && end >= layers.Until
            ? Origin.Single(new(creator, skill)) : weights.Convert(layers, creator, false, skill));
        available = end > 0 && source != null ? (end, source) : null;
    }

    internal void Observe(EvidenceObject row, IDictionary<int, Origin> effects)
    {
        var key = Text(row, "event_key");
        var time = clock.Time(row);
        var rate = Number(row.Get("bb_values") as EvidenceObject, "rate");
        if (key is Wrapper or Alias)
        {
            physical = spell = 0;
            basis = 0;
            spent = null;
            if (available is not { } status || status.End != time) return;
            available = null;
            if (rate > 0) spent = (time, rate, status.Source);
            return;
        }
        if (spent is not { } batch || batch.Time != time || Math.Abs(batch.Rate - rate) > 1e-6) return;
        var line = (int)Number(row, "line_no");
        if (key == Physical && physical == 0) physical = line;
        if (key == Spell && spell == 0) spell = line;
        Bind(effects);
    }

    internal void Confirm(EvidenceObject hit, IDictionary<int, Origin> effects)
    {
        if (spent is not { } batch || batch.Time != clock.Time(hit) ||
            Number(hit, "action_id") is not (44 or 58) || Number(hit, "damage_unit_index") != 0) return;
        var level = Layers(Number(hit, "skill_level"));
        if (level == 0) return;
        var rate = BaseRates[level - 1];
        var bonus = batch.Rate - rate;
        if (Math.Abs(bonus) > 1e-6 && Math.Abs(bonus - .08) > 1e-6) return;
        basis = rate;
        Bind(effects);
    }

    private void Bind(IDictionary<int, Origin> effects)
    {
        if (basis <= 0 || spent is not { } batch) return;
        var source = batch.Source with { Cap = basis, Until = double.PositiveInfinity, Units = 1, SpendId = batch.Source };
        if (physical > 0) effects[physical] = source;
        if (spell > 0) effects[spell] = source;
        if (physical > 0 && spell > 0) spent = null;
    }

    internal CorrosionConversion Fork() => (CorrosionConversion)MemberwiseClone();
}
