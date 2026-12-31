using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

// Copied on ingestion: support characters need not land a hit. Carry just the
// attribute consumed by each reviewed action, not a second copy of combat stats.
internal readonly record struct AbilityPanel(string Character, string Actor, long Time, int Line,
    double Value, double Basic, bool IntellectForm)
{
    internal static AbilityPanel[] Capture(EntityObservationState observations)
    {
        List<AbilityPanel>? panels = null;
        foreach (var (actor, observationsForActor) in observations.Timelines)
        foreach (var (time, snapshot) in observationsForActor)
        {
            var type = AbilityEffects.Attribute(snapshot.Template);
            if (type == 0) continue;
            // An incomplete replacement invalidates the older panel too.
            var value = snapshot.Attributes.GetValueOrDefault(type, double.NaN);
            var basic = snapshot.BasicAttributes.GetValueOrDefault(type, double.NaN);
            var intellect = snapshot.Template == AbilityEffects.Jue &&
                (!snapshot.Attributes.TryGetValue(41, out var wisd) || !double.IsFinite(wisd) || wisd >= value);
            (panels ??= []).Add(new(snapshot.Template!, actor, time, snapshot.LineNumber ?? 0, value, basic, intellect));
        }
        return panels?.ToArray() ?? [];
    }
}

internal static class AbilitySources
{
    private static AbilityPanel? At(IReadOnlyList<AbilityPanel> panels, EvidenceObject window, string caster)
    {
        var actor = Text(window, "source_actor_id");
        var start = Number(window, "start_ts_ms");
        var line = Number(window, "start_line_no");
        AbilityPanel? latest = null;
        foreach (var panel in panels)
        {
            if (panel.Character != caster || actor.Length > 0 && panel.Actor != actor ||
                panel.Time > start || line > 0 && panel.Line > line) continue;
            if (latest is { } prior)
            {
                if (actor.Length == 0 && panel.Actor != prior.Actor) return null;
                if (panel.Time < prior.Time || panel.Time == prior.Time && panel.Line < prior.Line) continue;
            }
            latest = panel;
        }
        return latest;
    }

    internal static IReadOnlyList<EvidenceObject> WithSources(IReadOnlyList<EvidenceObject> windows,
        IReadOnlyList<AbilityPanel> panels, StaticBaselineResult baseline)
    {
        if (panels.Count == 0 || baseline.Abilities is not { Count: > 0 } abilities) return windows;
        EvidenceObject[]? result = null;
        for (int i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            var caster = Text(window, "source_character_key");
            if (AbilityEffects.Zone(caster, Text(window, "event_key")) is not string zone ||
                !abilities.TryGetValue(caster, out var items) ||
                window.Get("bb_values") is not EvidenceObject board ||
                At(panels, window, caster) is not { IntellectForm: false } panel) continue;
            var rate = Number(board, caster == AbilityEffects.Arclight ? "pulse_up" : "rate");
            var type = AbilityEffects.Attribute(caster);
            // Will is Lino's main stat. The other four actions all use the caster's sub stat.
            var points = items.Points(type, caster == AbilityEffects.Lino ? type : 0,
                caster == AbilityEffects.Lino ? 0 : type, panel.Value, panel.Basic);
            var fraction = AbilityEffects.Fraction(caster, panel.Value, points, rate, items.Potential);
            if (fraction.Total <= 0) continue;
            (result ??= windows.ToArray())[i] = new(new Dictionary<string, EvidenceValue>(window.Fields)
            {
                ["_ability_fraction"] = fraction.Export(), ["_ability_rate"] = new EvidenceReal(rate),
                ["_ability_zone"] = new EvidenceText(zone)
            });
        }
        return result ?? windows;
    }

    internal static ItemAmounts Fraction(EvidenceObject window, string zone, double rate) =>
        window.Get("_ability_fraction") is EvidenceObject share && Text(window, "_ability_zone") == zone &&
        Math.Abs(Number(window, "_ability_rate") - rate) <= .000002 ? ItemAmounts.Read(share) : default;
}
