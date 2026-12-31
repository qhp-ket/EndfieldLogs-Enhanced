using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

// These permanent, self-only states can precede both the party panel and the
// challenge timer. Keep their observed coefficients separate from skill ranks.
public static class AbilityTalents
{
    private const string Insight = "buff_chr_0015_lifeng_talent_1", Defense = "buff_chr_0020_meurs_talent_0";

    public static bool IsPermanent(string? key) => key is Insight or Defense;

    internal static EvidenceObject[] Select(IReadOnlySet<string> actors, IReadOnlyList<EvidenceObject> records,
        bool hasTimedWeapon)
    {
        var hasTalent = actors.Contains("chr_0015_lifeng") || actors.Contains("chr_0020_meurs");
        if (!hasTalent && !hasTimedWeapon) return [];
        return records.Where(r => (hasTalent && IsPermanent(Text(r, "event_key"))) ||
            (hasTimedWeapon && TimedWeaponAbility.IsEffect(Text(r, "event_key")))).ToArray();
    }

    internal static bool ActiveSelf(EvidenceObject row, EvidenceObject hit, string actor, string source) =>
        Text(row, "target_actor_id") == source && Text(row, "source_actor_id") == source &&
        Text(row, "source_character_key") == actor && ReportSourcePreparation.DuringBuff(row, hit) &&
        row.Get("rdps_live_identity_conflict") is not EvidenceBoolean { Value: true } &&
        row.Get("rdps_conflicting_enable_state") is not EvidenceBoolean { Value: true } && Enabled(row, hit);

    internal static double Rate(EvidenceObject hit, IReadOnlyList<EvidenceObject> talents)
    {
        if (talents.Count == 0) return 0;
        var actor = Text(hit, "character_key");
        var key = actor switch { "chr_0015_lifeng" => Insight, "chr_0020_meurs" => Defense, _ => "" };
        var source = Text(hit, "source_actor_id");
        if (key.Length == 0 || source is "" or "0") return 0;
        double rate = 0;
        foreach (var row in talents)
        {
            if (Text(row, "event_key") != key || row.Get("bb_values") is not EvidenceObject board ||
                !ActiveSelf(row, hit, actor, source)) continue;
            var value = Number(board, key == Insight ? "atk_up" : "rate");
            var rounded = Math.Round(value, 4);
            if (Math.Abs(value - rounded) > 1e-7 ||
                (key == Insight ? rounded is not (.001 or .0015 or .002) : rounded is not (1 or 1.2)) ||
                rate > 0 && rate != rounded) return 0;
            rate = rounded;
        }
        return rate;
    }

    private static bool Enabled(EvidenceObject row, EvidenceObject hit)
    {
        if (row.Get("enable_observations") is not EvidenceArray { Items.Count: > 0 } observations) return true;
        var stamp = (Number(hit, "ts_ms"), Number(hit, "line_no"));
        (double, double) latest = (-1, -1);
        var enabled = true;
        foreach (var entry in observations.Items.OfType<EvidenceObject>())
        {
            var time = (Number(entry, "ts_ms"), Number(entry, "line_no"));
            if (time.CompareTo(stamp) > 0 || time.CompareTo(latest) < 0) continue;
            latest = time;
            enabled = entry.Get("enabled") is EvidenceBoolean { Value: true };
        }
        return enabled;
    }
}
