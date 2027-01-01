using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Runtime.Overlays;
using static EndfieldLogs.Desktop.Presentation.EvidenceView;

namespace EndfieldLogs.Desktop.Overlays;

// Each window projects the same timer snapshot. No window's scope or row limit changes the source.
internal static class BuffRows
{
    private readonly record struct Timer(string Name, string Code, string Source, string Target, string TargetKey,
        bool Enemy, bool FromParty, int Stack, double Remaining, double Duration, int LayerCount, int Layer = 0);

    // Damage actions and internal control markers have their own lifetimes.
    // Show the timed reaction itself, never its trigger or its child marker.
    private static bool IsActionOrMarker(string code) => code is
        "buff_physical_before_airborne" or "buff_physical_before_knockdown" or "buff_physical_before_crushed" or
        "buff_physical_handle_cryst_break" or "buff_common_natural_natural_triggered_typhoea" or
        "buff_physical_crushed" or "buff_physical_do_crushed" or "buff_physical_airborne" or "buff_physical_knockdown" or
        "buff_common_airborne_with_lightning" or "buff_common_knockdown_with_lightning" or
        "buff_common_fire_fire_triggered" or "buff_common_cryst_cryst_triggered" or
        "buff_common_pulse_pulse_triggered" or "buff_common_natural_natural_triggered" or
        "buff_common_cryst_triggered_physical_break" or "buff_common_frozen" or "buff_common_do_frozen" or
        "buff_physical_fracture" or "buff_common_pulse_pulse_conduct_triggered" or
        "buff_common_cryst_cryst_frozen_triggered" or "buff_common_natural_natural_corrupt_triggered" or
        "buff_common_natural_fire_triggered_wrapper" or "buff_common_natural_cryst_triggered_wrapper" or
        "buff_common_natural_pulse_triggered_wrapper";

    private static IEnumerable<Timer> Ranked(EvidenceObject snapshot)
    {
        var timers = Rows(snapshot.Get("rows")).Select(row => new Timer(
            Text(row.Get("name")), Text(row.Get("code")), Text(row.Get("source")), Text(row.Get("target")),
            Text(row.Get("target_key")), row.Get("enemy") is EvidenceBoolean enemy ? enemy.Value :
                Text(row.Get("target")) == "敌方" || row.Get("enemy_bonus") is EvidenceBoolean { Value: true } ||
                row.Get("enemy_attachment") is EvidenceBoolean { Value: true },
            row.Get("from_party") is EvidenceBoolean party ? party.Value : row.Get("enemy_bonus") is EvidenceBoolean { Value: true },
            (int)(Number(row.Get("stack_group")) ?? 0), Number(row.Get("remaining")) ?? 0, Number(row.Get("duration")) ?? 0,
            (int)(Number(row.Get("layer_count")) ?? 0)))
            .Where(x => x.Name.Length > 0 && x.Duration >= 1 && x.Remaining > 0 &&
                !IsActionOrMarker(x.Code) && !BuffDisplayClassification.IsNoise(x.Code))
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
        if (party.Count < 2 || party.Count != members.Count) return timers.Where(x => x.Enemy);
        // Require coverage for each layer separately. One extra personal stack is not team-wide.
        var covered = timers.Where(x => !x.Enemy && party.Contains(x.TargetKey))
            .GroupBy(x => (x.Code, x.Source, x.Layer))
            .Where(g => g.Select(x => x.TargetKey).Distinct().Count() == party.Count)
            .Select(g => g.Key).ToHashSet();
        return timers.Where(x => x.Enemy ||
            party.Contains(x.TargetKey) && covered.Contains((x.Code, x.Source, x.Layer)));
    }

    private static IEnumerable<BuffRow> Pinned(EvidenceObject snapshot)
    {
        foreach (var row in Rows(snapshot.Get("wolf_blood")))
        {
            var source = Text(row.Get("source"));
            var count = (int)(Number(row.Get("count")) ?? 0);
            var maximum = (int)(Number(row.Get("maximum")) ?? 16);
            var remaining = Number(row.Get("remaining")) ?? 0;
            var duration = Number(row.Get("duration")) ?? 0;
            if (maximum <= 0 || count <= 0 && remaining <= 0) continue;
            yield return new("狼之绯-狼血", source, source, "狼之绯", remaining, duration,
                Stacks: count, Capacity: maximum);
        }
    }

    private static IEnumerable<Timer> SelectedSlots(IEnumerable<Timer> timers, EvidenceObject snapshot, EvidenceArray? slots)
    {
        var party = (snapshot.Get("slots") as EvidenceArray)?.Items ?? [];
        var selected = new HashSet<string>();
        foreach (var value in slots?.Items ?? [new EvidenceText("1")])
            if (int.TryParse(Text(value), out var slot) && slot >= 1 && slot <= party.Count &&
                party[slot - 1] is EvidenceText { Value.Length: > 0 } member) selected.Add(member.Value);
        return timers.Where(x => x.Enemy || selected.Contains(x.TargetKey));
    }

    public static BuffRow[] Select(EvidenceObject snapshot, string scope, int maximum,
        EnemyBuffFilter? enemies = null, EvidenceArray? slots = null, bool wolfBlood = true)
    {
        var timers = Ranked(snapshot).Where(x => x.Enemy ? enemies?.Includes(x.Code, x.FromParty) ?? true : x.TargetKey.Length > 0);
        var controlled = Text(snapshot.Get("controlled"));
        var visible = scope switch
        {
            "team" => Team(timers.ToArray(), snapshot),
            "active" => timers.Where(x => x.Enemy || x.TargetKey == controlled),
            "slot" => SelectedSlots(timers, snapshot, slots),
            "none" => timers.Where(x => x.Enemy),
            _ => timers,
        };
        // One cast can produce a UID for every teammate. Combine recipients only after scope and ranking.
        var countdown = visible.GroupBy(x => (x.Enemy, x.Source, x.Name, x.Layer, x.LayerCount, Remaining: Math.Ceiling(x.Remaining * 10) / 10, x.Duration))
            .Take(Math.Clamp(maximum, 1, 12)).Select(group =>
            {
                var item = group.Key;
                var targets = string.Join("、", group.Select(x => x.Target).Distinct(StringComparer.Ordinal));
                var codes = string.Join("\n", group.Select(x => x.Code).Distinct(StringComparer.Ordinal));
                return new BuffRow(item.Name, item.Source, targets, codes, item.Remaining, item.Duration, item.Layer, item.LayerCount);
            });
        return wolfBlood ? Pinned(snapshot).Concat(countdown).ToArray() : countdown.ToArray();
    }
}
