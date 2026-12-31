using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

internal readonly record struct TimedAbilityBonus(double Break, double Fragile)
{
    internal double Total => Break + Fragile;
}

// 负山: each trigger refreshes its own status, and the two statuses can coexist.
// A loadout or a proc alone cannot prove a change to the panel used for a hit.
internal static class TimedWeaponAbility
{
    internal const string Weapon = "wpn_lance_0012";
    private const string Break = "buff_wpn_lance_0012_attribute", Fragile = "buff_wpn_lance_0012_attribute2";

    internal static bool IsEffect(string key) => key is Break or Fragile;

    internal static TimedAbilityBonus Rate(EvidenceObject hit, IReadOnlyList<EvidenceObject> states)
    {
        var source = Text(hit, "source_actor_id");
        var actor = Text(hit, "character_key");
        if (source is "" or "0" || actor.Length == 0 ||
            hit.Get("attacker_stats_snapshot_ts_ms") is not EvidenceInteger snapshot ||
            hit.Get("attacker_stats_snapshot_line_no") is not EvidenceInteger line) return default;
        var panel = ((double)snapshot.Value, (double)line.Value);
        var stamp = (Number(hit, "ts_ms"), Number(hit, "line_no"));
        if (panel.CompareTo(stamp) > 0) return default;

        double first = 0, second = 0;
        foreach (var row in states)
        {
            var key = Text(row, "event_key");
            if (!IsEffect(key) || row.Get("bb_values") is not EvidenceObject board ||
                !AbilityTalents.ActiveSelf(row, hit, actor, source)) continue;
            var start = (Number(row, "ts_ms"), Number(row, "line_no"));
            if (panel.CompareTo(start) < 0) continue;
            // An observed end accounts for pauses. Without one, never project
            // beyond the observed or declared duration.
            if (row.Get("end_ts_ms") is EvidenceNull)
            {
                var duration = Number(row, "raw_duration_ms");
                if (duration <= 0) duration = Number(board, "duration") * 1000;
                if (!(duration > 0 && stamp.Item1 - start.Item1 < duration)) continue;
            }
            var value = Number(board, key == Break ? "all_attr_up" : "all_attr_up2");
            var rate = Math.Round(value, 3);
            if (Math.Abs(value - rate) > .000001 ||
                rate is not (.08 or .096 or .112 or .128 or .144 or .16 or .176 or .192 or .224)) return default;
            ref var current = ref (key == Break ? ref first : ref second);
            if (current != 0 && current != rate) return default;
            current = rate;
        }
        return new(first, second);
    }
}
