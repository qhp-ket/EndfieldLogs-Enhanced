using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class SiCombo(ResourceClock clock = default)
{
    internal const string Actor = "chr_0036_jsspsi", Marker = "buff_" + Actor + "_combo_skill_layercount";
    internal const string Cast = Actor + "_combo_skill", Area = Cast + "_abilityrange";
    internal const string Potential = "buff_" + Actor + "_combo_potential2", AttackCalc = Area + "_attack_calc";
    private sealed record LayersAtTrigger(EvidenceObject Marker, int Count, Origin? Source);
    private Dictionary<(string Target, double EndLine), Origin> pendingEnds = [];
    private Dictionary<(string Target, double End), Origin> fallback = [];
    private Dictionary<string, Origin> spent = [];
    private double consumedAt;
    private LayersAtTrigger? pending, active;
    private Dictionary<(string Owner, string Instance), (LayersAtTrigger? Layers, EvidenceObject Launch)> dragons = [];
    private (string Instance, double Time, Origin Source)? settled;
    private (double Time, string Dragon, Origin? Source)? launch;
    private (double Time, bool Fifth, double Rate)? calculation;
    private (EvidenceObject Row, double Rate, Origin Source)? attack;

    internal void Spent(string target, double time, Origin layers)
    {
        if (time != consumedAt) spent.Clear();
        consumedAt = time;
        // One trigger may reduce several layers of the same target separately.
        spent[target] = spent.TryGetValue(target, out var first)
            ? first.Append(layers) : layers;
    }

    // A conversion or absorption may have removed the original stack before
    // buff_end. Keep its last observed owners, but only release them at that line.
    internal void Track(string target, double end, double endLine, Origin layers)
    {
        if (endLine > 0) pendingEnds[(target, endLine)] = layers;
        else fallback[(target, end)] = layers;
    }

    internal void Detach(string target, double time, double line)
    {
        if (pendingEnds.Remove((target, line), out var layers)) Spent(target, time, layers);
    }

    private bool Valid(LayersAtTrigger trigger, EvidenceObject action)
    {
        var row = trigger.Marker;
        if (!clock.During(row, action)) return false;
        if (clock.End(row) > 0) return true;
        var duration = Number(row,"raw_duration_ms");
        return clock.Time(action) - clock.Time(row) < (duration > 0 ? duration : 6000);
    }

    private LayersAtTrigger? Take(EvidenceObject action)
    {
        var trigger = pending;
        pending = null;
        return trigger != null && Valid(trigger, action) ? trigger : null;
    }

    internal void Observe(EvidenceObject row)
    {
        var time = clock.Time(row);
        switch (Text(row, "event_key"))
        {
            case Marker:
                if (Text(row,"source_character_key") != Actor) break;
                foreach (var pair in fallback.Where(x => x.Key.End <= time).ToArray())
                {
                    if (pair.Key.End == time) Spent(pair.Key.Target, time, pair.Value);
                    fallback.Remove(pair.Key);
                }
                var largest = consumedAt == time ? spent.Values.MaxBy(x => x.Owners.Length) : null;
                var source = largest != null &&
                    spent.Values.Count(x => x.Owners.Length == largest.Owners.Length) == 1 ? largest : null;
                // Only confirmed triggers compete. A later attachment on the
                // same victim is not another trigger, and the counts never add.
                var count = largest?.Owners.Length ?? 0;
                if (pending is not { } prior || !Valid(prior, row) ||
                    Text(row,"uid") != Text(prior.Marker,"uid") || count > prior.Count)
                    pending = new(row, count, source);
                else if (count == prior.Count && count > 0)
                    pending = new(row, count, null);
                spent.Clear();
                break;
            case Cast:
                active = Take(row);
                launch = (time, "", active?.Source);
                calculation = null;
                settled = null;
                break;
            case Area:
                var id = (Text(row,"target_actor_id"), Text(row,"skill_inst_id"));
                if (Text(row,"phase") == "start")
                {
                    // The dragon copies the counter at launch. Ending the six-second
                    // marker a frame before its final hit must not erase the copy.
                    dragons[id] = (active ?? Take(row), row);
                    launch = (time, id.Item1, dragons[id].Layers?.Source);
                    active = null;
                }
                else
                {
                    dragons.Remove(id);
                    if (launch?.Dragon == id.Item1) launch = null;
                }
                break;
            case AttackCalc:
                if (launch is { } cast && (cast.Dragon == "" || cast.Dragon == Text(row, "target_actor_id")))
                    calculation = (time, Number(row, "action_id") == 19, Number(row, "value"));
                break;
            case Potential:
                if (Text(row, "source_character_key") == Actor) ApplyAttack(row, time);
                break;
        }
    }

    // P2 and the finisher read the same real counter. P5 adds one independent
    // layer supplied by Si; holes in the observed batch remain unassigned.
    private static Origin? Combined(Origin? observed, int total, bool fifth)
    {
        var real = total - (fifth ? 1 : 0);
        var owners = observed?.Owners ?? [];
        if (real is < 0 or > 4 || owners.Length > real || total == 0) return null;
        if (!fifth && observed == null) return null;
        if (!fifth && owners.Length == real) return observed;
        var extra = new string[total - owners.Length];
        Array.Fill(extra, "");
        if (fifth) extra[^1] = Actor;
        return observed?.Append(new(extra)) ?? new(extra);
    }

    private void ApplyAttack(EvidenceObject row, double time)
    {
        attack = null;
        var bb = row.Get("bb_values") as EvidenceObject;
        var rate = Number(bb, "potential2_count");
        var evidence = calculation;
        var cast = launch;
        calculation = null;
        launch = null;
        if (cast is not { } triggered || triggered.Time > time) return;
        if (evidence is { } observed && observed.Time == time)
        {
            if (rate == 0) rate = observed.Rate;
            if (Math.Abs(observed.Rate - rate) > 1e-6) return;
        }
        else
        {
            if (triggered.Time != time) return;
            evidence = null;
        }
        var count = (int)Math.Round((rate - .08) / .03);
        if (count is < 1 or > 5 || Math.Abs(rate - (.08 + .03 * count)) > 1e-6) return;
        // Without the calculation, five proves P5. A smaller unobserved
        // difference may be a missing real layer, so leave it unassigned.
        var fifth = evidence?.Fifth ?? count == 5;
        if (Combined(triggered.Source, count, fifth) is { } origin)
            attack = (row, rate, origin);
    }

    internal (double Fraction, Origin Source, int Line)? Bonus(EvidenceObject hit)
    {
        var basis = Number(hit, "_resource_attack_basis");
        if (basis <= 0 || attack is not { } current || !clock.During(current.Row, hit) ||
            clock.End(current.Row) == 0 && clock.Time(hit) - clock.Time(current.Row) >= 10000) return null;
        return ((current.Rate - .08) / (basis + current.Rate), current.Source, (int)Number(current.Row, "line_no"));
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        if (Text(hit,"skill_key") != Area || Number(hit,"action_id") is not (93 or 105))
            return null;
        var time = clock.Time(hit);
        var instance = Text(hit, "event_inst_id");
        var id = (Text(hit,"event_owner_id"), instance);
        var bound = dragons.TryGetValue(id, out var dragon);
        var saved = dragon.Layers;
        if (!bound)
        {
            if (dragons.Count > 0) return null;
            // Older traces have no entity lifecycle. Permit all victims of the
            // same finisher but never spend the marker on a second cast.
            if (settled is { } prior && prior.Instance == instance && prior.Time == time) return prior.Source;
            saved = active ?? Take(hit);
            active = null;
            settled = null;
        }
        if (saved == null && !bound) return null;
        var calc = hit.Get("calc_bb_values") as EvidenceObject;
        double Read(string id, string key) => Number(calc?.Get(id) as EvidenceObject, key);
        var normal = Number(hit,"action_id") == 105;
        var count = Layers(Read(normal ? "100" : "88", "combolayer_count"));
        var extra = Read(normal ? "101" : "89", "atk_scale_count");
        var total = Read(normal ? "103" : "91", "atk_scale_count");
        if (count == 0 || extra <= 0 || total <= extra) return null;
        if (Combined(saved?.Source, count, !normal) is not { } layers) return null;
        var origin = layers with { Fraction = extra / total, SpendId = dragon.Launch };
        if (!bound && instance.Length > 0) settled = (instance, time, origin);
        return origin;
    }

    internal SiCombo Fork()
    {
        var copy = (SiCombo)MemberwiseClone();
        copy.pendingEnds = new(pendingEnds);
        copy.fallback = new(fallback);
        copy.spent = new(spent);
        copy.dragons = new(dragons);
        return copy;
    }
}
