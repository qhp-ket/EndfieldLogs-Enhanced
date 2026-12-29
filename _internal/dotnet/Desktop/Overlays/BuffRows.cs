using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using static EndfieldLogs.Desktop.Presentation.EvidenceView;

namespace EndfieldLogs.Desktop.Overlays;

// Each window projects the same timer snapshot. No window's scope or row limit changes the source.
internal static class BuffRows
{
    private readonly record struct Timer(string Name, string Code, string Source, string Target, string TargetKey,
        bool SharedEnemyEffect, int Stack, double Remaining, double Duration, int LayerCount, int Layer = 0);

    // These short-lived actions create a separate status with its own UID and duration.
    // Showing the action as well would announce expiry just after the effect starts.
    private static bool IsTrigger(string code) => code is
        "buff_physical_fracture" or "buff_common_pulse_pulse_conduct_triggered" or
        "buff_common_cryst_cryst_frozen_triggered" or "buff_common_natural_natural_corrupt_triggered" or
        "buff_common_natural_fire_triggered_wrapper" or "buff_common_natural_cryst_triggered_wrapper" or
        "buff_common_natural_pulse_triggered_wrapper";

    private static IEnumerable<Timer> Ranked(EvidenceObject snapshot)
    {
        var timers = Rows(snapshot.Get("rows")).Select(row => new Timer(
            Text(row.Get("name")), Text(row.Get("code")), Text(row.Get("source")), Text(row.Get("target")),
            Text(row.Get("target_key")), row.Get("enemy_bonus") is EvidenceBoolean { Value: true } ||
                row.Get("enemy_attachment") is EvidenceBoolean { Value: true },
            (int)(Number(row.Get("stack_group")) ?? 0), Number(row.Get("remaining")) ?? 0, Number(row.Get("duration")) ?? 0,
            (int)(Number(row.Get("layer_count")) ?? 0)))
            .Where(x => x.Name.Length > 0 && x.Duration >= 1 && x.Remaining > 0 &&
                !IsTrigger(x.Code) && !BuffDisplayClassification.IsNoise(x.Code))
            .OrderBy(x => x.Remaining).ThenBy(x => x.Name, StringComparer.Ordinal);
        // Rank exact expiry times per recipient, before rounding. Ties still occupy distinct layers.
        Dictionary<int, int> ranks = [];
        foreach (var timer in timers)
        {
            if (timer.Stack <= 0) { yield return timer; continue; }
            var layer = ranks[timer.Stack] = ranks.GetValueOrDefault(timer.Stack) + 1;
            yield return timer with { Layer = layer };
        }
    }

    private static IEnumerable<Timer> Team(Timer[] timers, EvidenceObject snapshot)
    {
        var members = (snapshot.Get("party") as EvidenceArray)?.Items ?? [];
        var party = members.OfType<EvidenceText>().Select(x => x.Value).Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
        if (party.Count < 2 || party.Count != members.Count) return timers.Where(x => x.SharedEnemyEffect);
        // Require coverage for each layer separately. One extra personal stack is not team-wide.
        var covered = timers.Where(x => party.Contains(x.TargetKey))
            .GroupBy(x => (x.Code, x.Source, x.Layer))
            .Where(g => g.Select(x => x.TargetKey).Distinct().Count() == party.Count)
            .Select(g => g.Key).ToHashSet();
        return timers.Where(x => x.SharedEnemyEffect ||
            party.Contains(x.TargetKey) && covered.Contains((x.Code, x.Source, x.Layer)));
    }

    public static BuffRow[] Select(EvidenceObject snapshot, string scope, int maximum)
    {
        var timers = Ranked(snapshot);
        var controlled = Text(snapshot.Get("controlled"));
        var visible = scope switch
        {
            "team" => Team(timers.ToArray(), snapshot),
            "active" => timers.Where(x => x.SharedEnemyEffect || controlled.Length > 0 && x.TargetKey == controlled),
            _ => timers,
        };
        // One cast can produce a UID for every teammate. Combine recipients only after scope and ranking.
        return visible.GroupBy(x => (x.Source, x.Name, x.Layer, x.LayerCount, Remaining: Math.Ceiling(x.Remaining * 10) / 10, x.Duration))
            .Take(Math.Clamp(maximum, 1, 12)).Select(group =>
            {
                var item = group.Key;
                var targets = string.Join("、", group.Select(x => x.Target).Distinct(StringComparer.Ordinal));
                var codes = string.Join("\n", group.Select(x => x.Code).Distinct(StringComparer.Ordinal));
                return new BuffRow(item.Name, item.Source, targets, codes, item.Remaining, item.Duration, item.Layer, item.LayerCount);
            }).ToArray();
    }
}
