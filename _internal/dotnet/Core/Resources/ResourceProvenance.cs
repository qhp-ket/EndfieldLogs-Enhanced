using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Empty slots are observations with no reliable owner. Never renormalize them away.
internal sealed record Origin(string[] Owners, double Fraction = 1, double Until = double.PositiveInfinity,
    double Cap = double.PositiveInfinity, double BaseUntil = 0, double BaseFraction = 0)
{
    // Weights represent generated resources only. Conversion never includes the eventual payout.
    internal IReadOnlyDictionary<string, double>? Weights { get; init; }
    internal IEnumerable<KeyValuePair<string,double>> Shares()
    {
        if (Weights != null) return Weights;
        return Owners.GroupBy(x => x).Select(g => new KeyValuePair<string,double>(g.Key, (double)g.Count() / Owners.Length));
    }

    internal static Origin Mix(params (Origin? Source, double Weight)[] parts)
    {
        Dictionary<string,double> weights = [];
        foreach (var (source, weight) in parts)
        {
            if (source == null || weight <= 0) continue;
            foreach (var (key, share) in source.Shares())
                weights[key] = weights.GetValueOrDefault(key) + share * weight;
        }
        return new([]) { Weights = weights };
    }

    internal static Origin Pool(IEnumerable<Origin> items, int count) =>
        Mix(items.Take(count).Select(item => ((Origin?)item, 1d / count)).ToArray());
}

internal sealed class ResourceProvenance(ResourceWeights? options = null)
{
    private readonly ResourceWeights weights = options ?? ResourceWeights.Default;
    private sealed class Stack(string element, EvidenceObject first)
    {
        internal readonly string Element = element;
        internal readonly List<string> Owners = []; // one identity per generation, including unknown slots
        internal readonly string Uid = Text(first, "uid");
        internal readonly double End = Number(first, "end_ts_ms");
        internal readonly double EndLine = Number(first, "end_line_no");
        internal double Expires;
        internal bool Available(double time) => time <= (End > 0 ? End : Expires);
        internal Origin? Consume(int count)
        {
            if (count is < 1 or > 4 || Owners.Count > count) return null;
            return new([.. Owners, .. Enumerable.Repeat("", count - Owners.Count)]);
        }
    }

    private Stack? physical, spell, released;
    private readonly Dictionary<string, (string Key, string Actor, Origin Origin, double End)> instances = [];
    private readonly Dictionary<int, Origin> effects = [];
    private readonly List<Origin> thunder = [];
    internal (double Time, Origin Layers)? PulseConsumption { get; private set; }
    internal (double End, int Rank, Origin Source)? Conduction { get; private set; }
    private (double End, Origin Source)? freeze;
    private string frozenUid = "";
    private (double Time, string Uid, Origin Source)? broken;
    internal Origin? Detach(double line)
    {
        if (spell is not { } current || current.EndLine != line) return null;
        released = current;
        spell = null;
        return new([.. current.Owners]);
    }

    private Stack? AtConsumption(double time) => released?.End == time ? released : spell;

    internal void ClearSpell(double time)
    {
        if (released?.End == time) released = null;
        else spell = null;
    }

    internal (double End, double EndLine, Origin Layers)? SpellSnapshot => spell is { Owners.Count: > 0 } current
        ? (current.End, current.EndLine, new([.. current.Owners])) : null;

    internal Origin? Attached(string element, double time) =>
        AtConsumption(time) is { } active && active.Element == element && active.Available(time) ? new([.. active.Owners]) : null;

    internal Origin? TakeNatural(double time)
    {
        if (spell is not { Element: "natural" } active || !active.Available(time) || active.Owners.Count == 0) return null;
        var owner = active.Owners[0];
        active.Owners.RemoveAt(0);
        if (active.Owners.Count == 0) spell = null;
        return new([owner]);
    }
    private double thunderExpires, thunderEnd, detonation;
    private (double Time, string Actor, string School, string Element, Origin Origin)? reaction;
    private Origin? freezeResource;
    private (double Time, string Actor, double Until, double Cap, int Count)? ordinary;
    private (double Time, string Actor, Stack Stack)? frozen;

    internal Origin? Effect(int line) => effects.GetValueOrDefault(line);
    internal Origin? ExpiringGuard(double time, int count) =>
        physical is { End: > 0 } stack && stack.End == time ? stack.Consume(count) : null;

    internal void Observe(EvidenceObject row)
    {
        var key = Text(row, "event_key");
        var time = Number(row, "ts_ms");
        var actor = Text(row, "source_character_key");
        var uid = Text(row, "uid");
        var bb = row.Get("bb_values") as EvidenceObject;
        var end = Number(row, "end_ts_ms");
        if (Attachment(key) is { } element)
        {
            if (element != "physical") { frozen = null; reaction = null; }
            ref var stack = ref (element == "physical" ? ref physical : ref spell);
            // A real UID opens a group. Additional layers usually carry the sentinel UID.
            if (stack is null || !stack.Available(time) || element != stack.Element || uid != "" && uid != stack.Uid)
                stack = new(element, row);
            else if (uid != "" && uid == stack.Uid) return;
            stack.Expires = time + 20_000;
            if (stack.Owners.Count < 4) stack.Owners.Add(actor);
            return;
        }
        if (key is "buff_common_try_natural_fire_triggered" or "buff_common_try_natural_cryst_triggered"
            or "buff_common_try_natural_pulse_triggered")
        {
            var duration = Number(bb, "corrupt_duration");
            var cap = Math.Abs(Number(bb, "max_def_decrease"));
            if (duration > 0 && cap > 0) ordinary = (time, actor, time + 1000 * duration, cap, Layers(Number(bb, "consumed_layer")));
            return;
        }

        var count = Layers(Number(bb, "count"));
        Origin? origin = null;
        if (key is Crush or Fracture)
        {
            if (physical?.Available(time) == true && (physical.End == 0 || physical.End == time)) origin = physical.Consume(count);
            physical = null;
            if (key == Crush && thunderEnd == time) detonation = time;
        }
        else if (key is Frozen or FrozenMarker)
        {
            // The reaction helper can end before the actual freeze. Carry its source
            // into the status that is removed by a subsequent physical break.
            if (reaction is { School: "cryst" } cold && cold.Time == time && end > time)
            {
                freeze = freezeResource == null ? null : (end, freezeResource);
                if (key == Frozen) frozenUid = uid;
            }
        }
        else if (key == Shatter && freeze is { } ice && ice.End == time)
        {
            origin = ice.Source;
            broken = (time, frozenUid, origin);
            freeze = null;
        }
        else if (Reaction(key) is { } school)
        {
            string? reactionElement = null;
            if (AtConsumption(time) is { } active && active.End == time && (active.Element != school || key == Conduct || actor == "chr_0017_yvonne" && school == "cryst"))
            {
                var consumed = Layers(Number(bb, "consumed_layer"));
                if (school == "natural" && ordinary is { } raw && raw.Time == time && raw.Actor == actor)
                    consumed = raw.Count;
                if (school == "cryst" && actor == "chr_0017_yvonne") frozen = (time, actor, active);
                reactionElement = active.Element;
                var forced = key == Conduct && actor == Minghe && active.Element == "pulse";
                if (forced) consumed = count == 4 && active.Owners.Count == 4 ? 4 : count - 1;
                origin = active.Consume(forced || consumed > 0 ? consumed : active.Owners.Count);

                ClearSpell(time);
                reaction = origin is null ? null : (time, actor, school, active.Element, origin);
            }
            else if (reaction is { } prior && prior.Time == time && prior.Actor == actor && prior.School == school)
            {
                origin = prior.Origin;
                reactionElement = prior.Element;
            }

            if (school == "natural" && origin != null)
            {
                if (ordinary is { } basis && basis.Time == time && basis.Actor == actor)
                    origin = origin with { Until = basis.Until, Cap = basis.Cap };
                else if (actor == "chr_0032_lizhiyan" && StatusEffect(key, "physical")) return;
            }
            if (school == "cryst")
            {
                frozenUid = "";
                var converted = key == "buff_common_cryst_cryst_frozen_triggered_do" ||
                    actor == "chr_0017_yvonne" && reactionElement == "cryst";
                freezeResource = weights.Convert(origin, actor, converted);
                freeze = end > time && freezeResource != null ? (end, freezeResource) : null;
            }
            if (key is Conduct or "buff_common_pulse_cryst_triggered" or "buff_common_pulse_fire_triggered"
                or "buff_common_pulse_natural_triggered" && count is >= 1 and <= 4)
            {
                var forced = key == Conduct && actor == Minghe && reactionElement is null or "pulse";
                // Minghe supplies a native level independently of the optional conversion
                // credit. Neither changes the observed rank, status payout or potential stacks.
                var converted = weights.Convert(origin, actor, SkillConduction(row, reactionElement));
                var resource = forced
                    ? new Origin([actor, .. converted?.Owners ?? Enumerable.Repeat("", count - 1)])
                    : converted ?? new Origin([""]);
                Conduction = (end, count, resource);
                if (actor == Minghe)
                {
                    if (time > thunderExpires || thunderEnd > 0 && time > thunderEnd) thunder.Clear();
                    thunderExpires = time + 60_000;
                    thunder.AddRange(Enumerable.Repeat(resource, Math.Min(count, 12 - thunder.Count)));
                }
                if (forced && origin != null)
                {
                    PulseConsumption = (time, origin);
                    // Only forced conduction has a native 12 s baseline. It has no bearing on
                    // the independent ownership of the stored thunder or potential stacks.
                    var duration = Number(bb, "duration");
                    origin = count is >= 2 and <= 4 && duration == 6 * (count + 1)
                        ? origin with { BaseUntil = time + 12000, BaseFraction = 3d / (count + 2) }
                        : null;
                }
            }
        }
        else if (key == Thunder && uid != "" && actor == Minghe) thunderEnd = end;

        if (origin is null || actor.Length == 0) return;
        if (uid != "") instances[uid] = (key, actor, origin, end);
        effects[(int)Number(row, "line_no")] = origin;
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        var key = Text(hit, "skill_key");
        var actor = Text(hit, "character_key");
        var time = Number(hit, "ts_ms");
        if (key == Frozen && broken is { } shatter && shatter.Time == time && shatter.Uid.Length > 0 &&
            shatter.Uid == Text(hit, "event_inst_id")) return shatter.Source;
        if (key is Crush or Fracture or Shatter || Reaction(key) != null)
        {
            if (instances.TryGetValue(Text(hit, "event_inst_id"), out var instance)
                && instance.Key == key && instance.Actor == actor && (instance.End == 0 || time <= instance.End))
                return instance.Origin;
            return null;
        }
        if (key == Explosion && actor == Minghe)
        {
            var dyn = hit.Get("dynamic_bb_values") as EvidenceObject;
            var ratio = Number(dyn, "8") / Number(dyn, "7");
            var valid = detonation > 0 && time >= detonation && time - detonation <= 1000
                && thunder.Count > 0 && Math.Abs(ratio - thunder.Count) < .001;
            Origin? origin = valid ? Origin.Pool(thunder, thunder.Count) : null;
            thunder.Clear();
            detonation = 0;
            return origin;
        }
        var stack = AtConsumption(time);
        if (frozen is { } saved && saved.Time == time && saved.Actor == actor) stack = saved.Stack;
        if (stack == null || stack.End != time) return null;
        var (count, fraction) = Enhancement(hit, stack.Element, stack.Owners.Count);
        if (count == 0) return null;
        if (stack == AtConsumption(time)) ClearSpell(time);
        frozen = null;
        if (stack.Consume(count) is not { } owners) return null;

        return owners with { Fraction = fraction };
    }
}
