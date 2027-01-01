using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// One target's cold vulnerability. The parent and its gameplay child are
// alternative effect identities, not two separate payments.
internal sealed class LastRiteTalent
{
    internal const string Actor = "chr_0026_lastrite";
    internal const string Key = "buff_" + Actor + "_talent_1_vul";
    internal const string Child = "buff_common_affixes_vulnerable_crystal_default_child";
    private (double Time, Origin Source)? consumed;
    private (double Time, Origin Source)? parent;

    internal void Spent(double time, Origin source) => consumed = (time, source);

    internal Origin? Observe(EvidenceObject row, double time, Origin? ending)
    {
        var bb = row.Get("bb_values") as EvidenceObject;
        var rate = Number(bb, "crystal_vul");
        if (rate == 0) rate = Number(bb, "rate");
        if (Text(row, "event_key") == Child && parent is { } wrapper && wrapper.Time == time)
            return Math.Abs(wrapper.Source.Cap - rate) < 1e-6 ? wrapper.Source : null;
        parent = null;
        var source = consumed is { } earlier && earlier.Time == time ? earlier.Source : ending;
        if (source == null || source.Owners.Length is < 1 or > 4) return null;
        var unit = rate / source.Owners.Length;
        if (Math.Abs(unit - .02) > 1e-6 && Math.Abs(unit - .04) > 1e-6) return null;
        // The ultimate's own vulnerability amplification does not belong to the stack.
        var result = source with { Cap = rate };
        if (Text(row, "event_key") == Key) parent = (time, result);
        return result;
    }

    internal LastRiteTalent Fork() => (LastRiteTalent)MemberwiseClone();
}
