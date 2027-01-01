using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// One enemy's active ailments. Infliction supplies provenance, never credit.
// A listed hit must spend the matching status on that enemy; being active is not enough.
internal sealed class StatusConsumption
{
    private const string Arclight = "chr_0007_ikut", Wulfgard = "chr_0006_wolfgd", Yvonne = "chr_0017_yvonne";
    internal (double End, int Rank, Origin Source)? Conduction { get; set; }
    internal (double End, Origin Source)? Burning { get; set; }
    private (double End, Origin Source)? freeze;
    private string frozenUid = "";
    private (double Time, string Uid, Origin Source)? broken;

    internal void Freeze(double end, Origin? source, string? uid)
    {
        freeze = end > 0 && source != null ? (end, source) : null;
        if (uid != null) frozenUid = uid;
    }

    internal Origin? Shatter(double time)
    {
        if (freeze is not { } ice || ice.End != time) return null;
        broken = (time, frozenUid, ice.Source with { Units = 1 });
        freeze = null;
        return broken.Value.Source;
    }

    internal Origin? SpendConduction(double time)
    {
        if (Conduction is not { } pulse || pulse.End != time) return null;
        Conduction = null;
        return pulse.Source;
    }

    internal Origin? Direct(EvidenceObject hit, string actor, string key, double time)
    {
        if (key == Frozen && broken is { } shatter && shatter.Time == time && shatter.Uid.Length > 0 &&
            shatter.Uid == Text(hit, "event_inst_id")) return shatter.Source;
        if (actor is not (Yvonne or Arclight or Wulfgard) || time <= 0 || Number(hit, "damage_unit_index") != 0)
            return null;
        switch (actor, key, Number(hit, "action_id"))
        {
            case (Yvonne, Yvonne + "_ult_attack_end", 19 or 26) when freeze is { } ice && ice.End == time:
                // Only the extra hit consumes freeze. The heavy hit (14/21) stays with Yvonne.
                freeze = null;
                return ice.Source with { Units = 1 };
            case (Arclight, Arclight + "_normal_skill", 42):
                return SpendConduction(time);
            case (Wulfgard, Wulfgard + "_normal_skill_plus_projhit", 10):
                // 12 is the failure branch. When two statuses end together the
                // log cannot tell which one powered this shot. Do not guess.
                var fire = Burning is { } burn && burn.End == time ? burn.Source with { Units = 1 } : null;
                var electric = SpendConduction(time);
                if (fire != null) Burning = null;
                return fire != null && electric != null ? null : fire ?? electric;
            default:
                return null;
        }
    }

    internal StatusConsumption Fork() => (StatusConsumption)MemberwiseClone();
}
