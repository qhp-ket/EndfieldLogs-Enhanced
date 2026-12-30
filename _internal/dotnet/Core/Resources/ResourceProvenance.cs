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

    // A level that exists without converting the inputs keeps its own provenance.
    // Mix by pre-cap levels, never by the number of votes inside the conversion.
    internal static Origin WithIndependentLevel(Origin? converted, int layers, Origin? independent) =>
        Mix((converted, (double)layers / (layers + 1)), (independent, 1d / (layers + 1)));
}

internal sealed class ResourceProvenance(ResourceWeights? options = null)
{
    private readonly ResourceWeights weights = options ?? ResourceWeights.Default;
    private sealed class Stack(string element, EvidenceObject first)
    {
        internal readonly string Element = element;
        internal readonly List<string> Owners = []; // one identity per generation, including unknown slots
        internal readonly string Uid = Text(first, "uid");
        internal double End = ObservedEnd(first);
        internal double EndLine = Number(first, "end_line_no");
        internal double Expires;
        // A same-element burst may have no separate attachment row. It is only
        // usable when the combo's exact counter confirms a missing layer.
        internal (double Time, string Actor)? UnpairedPulse;
        internal bool Available(double time) => time <= (End > 0 ? End : Expires);
        internal Origin? Consume(int count)
        {
            if (count is < 1 or > 4 || Owners.Count > count) return null;
            return new([.. Owners, .. Enumerable.Repeat("", count - Owners.Count)]);
        }
    }

    private Stack? physical, releasedGuard, spell, released;
    private readonly Queue<string> reducedNatural = [];
    private double reductionTime = double.NaN;
    private readonly Dictionary<string, (string Key, string Actor, Origin Origin, double End)> instances = [];
    private readonly Dictionary<int, Origin> effects = [];
    private readonly List<Origin> thunder = [];
    internal (double Time, Origin Layers)? PulseConsumption { get; private set; }
    internal StatusConsumption Status { get; } = new();
    internal (double End, int Rank, Origin Source)? Conduction => Status.Conduction;
    // A buff_end can precede a new generation and the consuming action
    // in one packet. Never charge the replacement to the previous consumer.
    internal void DetachGuard(double line)
    {
        if (physical?.EndLine != line) return;
        releasedGuard = physical;
        physical = null;
    }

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

    internal void ClearEndedSpell(double time)
    {
        if (AtConsumption(time)?.End == time) ClearSpell(time);
    }

    internal void Reduce(EvidenceObject row)
    {
        var element = Attachment(Text(row, "attachment"));
        var stack = element == "physical" ? physical : spell;
        var remaining = Layers(Number(row, "remaining_layers"));
        var time = Number(row, "ts_ms");
        if (element == null || stack == null || stack.Element != element || stack.Uid != Text(row, "uid") ||
            remaining == 0 || !stack.Available(time)) return;
        if (reductionTime != time) { reducedNatural.Clear(); reductionTime = time; }
        // The consuming action can precede or follow its counter update. Reconcile
        // against the absolute count so it cannot remove the same layer twice.
        while (stack.Owners.Count > remaining)
        {
            if (element == "natural") reducedNatural.Enqueue(stack.Owners[0]);
            stack.Owners.RemoveAt(0);
        }
    }

    internal Origin? TakeNatural(double time)
    {
        if (reductionTime == time && reducedNatural.TryDequeue(out var consumed)) return new([consumed]);
        if (AtConsumption(time) is not { Element: "natural" } active || !active.Available(time) || active.Owners.Count == 0) return null;
        var owner = active.Owners[0];
        active.Owners.RemoveAt(0);
        if (active.Owners.Count == 0) ClearSpell(time);
        return new([owner]);
    }
    private double thunderExpires, thunderEnd;
    private (double Time, int Count, Origin Source)? detonation;
    private (double Time, string Actor, string School, string Element, Origin Origin)? reaction;
    private CorrosionConversion? corrosion;
    private Origin? freezeResource;
    private (double Time, string Actor, double Until, double Cap, int Count)? ordinary;
    private (double Time, string Actor, Stack Stack)? frozen;

    internal Origin? Effect(int line) => effects.GetValueOrDefault(line);
    private Stack? GuardAt(double time) => releasedGuard?.End == time ? releasedGuard : physical;
    internal Origin? ExpiringGuard(double time, int count) =>
        GuardAt(time) is { End: > 0 } stack && stack.End == time ? stack.Consume(count) : null;

    internal void Observe(EvidenceObject row, ConductionInputs? conversion = null)
    {
        var key = Text(row, "event_key");
        PulseConsumption = null;
        var time = Number(row, "ts_ms");
        var actor = Text(row, "source_character_key");
        var uid = Text(row, "uid");
        var bb = row.Get("bb_values") as EvidenceObject;
        var end = ObservedEnd(row);
        if (key is CorrosionConversion.Wrapper or CorrosionConversion.Alias or CorrosionConversion.Physical or CorrosionConversion.Spell)
        {
            if (actor == CorrosionConversion.Actor) corrosion?.Observe(row, effects);
            return;
        }
        if (Attachment(key) is { } element)
        {
            // A forced freeze has already consumed its batch. Its damage can
            // follow a replacement attachment within the same millisecond.
            if (element != "physical") reaction = null;
            ref var stack = ref (element == "physical" ? ref physical : ref spell);
            // A real UID opens a group. Additional layers usually carry the sentinel UID.
            if (stack is null || !stack.Available(time) || element != stack.Element || uid != "" && uid != stack.Uid)
                stack = new(element, row);
            else if (uid != "" && uid == stack.Uid)
            {
                // A snapshot may be the only row carrying the final removal.
                // It does not establish another application or extend the timer.
                if (end > 0)
                {
                    stack.End = end;
                    stack.EndLine = Number(row, "end_line_no");
                }
                return;
            }
            if (stack.UnpairedPulse == (time, actor)) stack.UnpairedPulse = null;
            // EnhanceAndRefresh renews the entire stack even at the cap.
            var durationMs = Number(row, "raw_duration_ms");
            if (durationMs <= 0) durationMs = Number(bb, "duration") * 1000;
            stack.Expires = time + (durationMs > 0 ? durationMs : 20_000);
            LayerHistory.Grant(stack.Owners, 4, actor);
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

        if (key == ConductionSignals.PulseBurst && AtConsumption(time) is { Element: "pulse" } pulse && pulse.Available(time))
        {
            pulse.UnpairedPulse = pulse.UnpairedPulse == null ? (time, actor) : (-1, "");
            return;
        }
        var count = Layers(Number(bb, "count"));
        Origin? origin = null;
        if (key is Crush or Fracture)
        {
            if (GuardAt(time) is { } guard && guard.Available(time) && (guard.End == 0 || guard.End == time))
            {
                origin = guard.Consume(count);
                if (guard == releasedGuard) releasedGuard = null;
                else physical = null;
            }
            if (key == Crush && thunderEnd > 0 && thunderEnd == time && thunder.Count > 0)
            {
                detonation = (time, thunder.Count, Origin.Pool(thunder, thunder.Count));
                thunder.Clear();
                thunderEnd = 0;
            }
        }
        else if (key is Frozen or FrozenMarker)
        {
            // The reaction helper can end before the actual freeze. Carry its source
            // into the status that is removed by a subsequent physical break.
            if (reaction is { School: "cryst" } cold && cold.Time == time && end > time)
            {
                Status.Freeze(end, freezeResource, key == Frozen ? uid : null);
            }
        }
        else if (key == Shatter) origin = Status.Shatter(time);
        else if (Reaction(key) is { } school)
        {
            string? reactionElement = null;
            var spentAttachment = false;
            var directRank = school == "pulse" && DirectConduction(row, actor, count, bb);
            var yvonne = school == "cryst" && actor == "chr_0017_yvonne";
            if (!directRank && AtConsumption(time) is { } active && active.End == time &&
                ConsumesAttachment(key, actor, school, active.Element))
            {
                var consumed = Layers(Number(bb, "consumed_layer"));
                if (school == "natural" && ordinary is { } raw && raw.Time == time && raw.Actor == actor)
                    consumed = raw.Count;
                if (key == ForcedFreeze && consumed == 0 && (yvonne || actor == "chr_0024_deepfin")) consumed = count;
                if (yvonne) frozen = (time, actor, active);
                reactionElement = active.Element;
                var forced = key == Conduct && actor == Minghe && active.Element == "pulse";
                if (forced) consumed = count == 4 && active.Owners.Count == 4 ? 4 : count - 1;
                if (conversion is { } observed && active.Element == "pulse")
                {
                    consumed = observed.Layers;
                    if (consumed == active.Owners.Count + 1 && active.UnpairedPulse is { Time: >= 0 } burst)
                        active.Owners.Add(burst.Actor);
                }
                origin = active.Consume(forced || consumed > 0 ? consumed : active.Owners.Count);
                spentAttachment = origin != null;

                ClearSpell(time);
                reaction = origin is null ? null : (time, actor, school, active.Element, origin);
            }
            else if (!directRank && reaction is { } prior && prior.Time == time && prior.Actor == actor && prior.School == school)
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
            if (key is "buff_common_natural_cryst_triggered" or "buff_common_natural_fire_triggered" or
                "buff_common_natural_pulse_triggered" or "buff_common_natural_natural_corrupt_do")
                (corrosion ??= new()).Register(end, actor, origin, weights);
            if (key is "buff_common_fire_cryst_triggered" or "buff_common_fire_natural_triggered" or "buff_common_fire_pulse_triggered")
            {
                var burning = weights.Convert(origin, actor, false);
                Status.Burning = burning != null && end > time ? (end, burning) : null;
            }
            if (school == "cryst")
            {
                var converted = key == ForcedFreeze || yvonne && (reactionElement == "cryst" ||
                    Text(row, "source_skill_key") == "chr_0017_yvonne_normal_skill_projhit");
                freezeResource = weights.Convert(origin, actor, converted);
                Status.Freeze(end, freezeResource, "");
            }
            if (key is Conduct or "buff_common_pulse_cryst_triggered" or "buff_common_pulse_fire_triggered"
                or "buff_common_pulse_natural_triggered" && count is >= 1 and <= 4)
            {
                var forced = key == Conduct && actor == Minghe && reactionElement is null or "pulse";
                // Minghe supplies a native level independently of the optional conversion
                // credit. Neither changes the observed rank, status payout or potential stacks.
                var converted = weights.Convert(origin, actor, SkillConduction(row, reactionElement));
                var resource = forced
                    ? Origin.WithIndependentLevel(converted, conversion?.Layers ?? origin?.Owners.Length ?? count - 1, new([actor]))
                    : converted ?? new Origin([""]);
                // Direct application (Pelica / Liino) leaves same-tick attachments
                // available to their actual consumer.
                if (directRank) resource = new([actor]);
                if (conversion is { Upgraded: true } combo)
                {
                    var previous = Conduction is { } priorStatus && priorStatus.End == time ? priorStatus.Source : null;
                    resource = Origin.WithIndependentLevel(converted, combo.Layers, previous);
                    origin = Origin.WithIndependentLevel(origin, combo.Layers, previous);
                }
                Status.Conduction = (end, count, resource);
                if (actor == Minghe && row.Get("snapshot_update") is not EvidenceBoolean { Value: true })
                {
                    // A real buff_end accounts for pauses and duration refreshes.
                    if (time > (thunderEnd > 0 ? thunderEnd : thunderExpires))
                    {
                        thunder.Clear();
                        thunderEnd = 0;
                    }
                    thunderExpires = time + 60_000;
                    // An unconfirmed conversion at the cap cannot displace old
                    // sources. A fresh expenditure funds the whole equivalent batch.
                    var granted = spentAttachment ? count : Math.Min(count, 12 - thunder.Count);
                    LayerHistory.Grant(thunder, 12, resource, granted);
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
        else if (key == Thunder && actor == Minghe)
        {
            if (uid != "" && end > 0) thunderEnd = end;
            var duration = Number(bb, "duration");
            if (duration > 0) thunderExpires = time + duration * 1000;
        }

        if (origin is null || actor.Length == 0) return;
        if (uid != "") instances[uid] = (key, actor, origin, end);
        effects[(int)Number(row, "line_no")] = origin;
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        var key = Text(hit, "skill_key");
        var actor = Text(hit, "character_key");
        var time = Number(hit, "ts_ms");
        if (key == CorrosionConversion.Skill && actor == CorrosionConversion.Actor) corrosion?.Confirm(hit, effects);
        if (Status.Direct(hit, actor, key, time) is { } spentStatus) return spentStatus;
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
            var spent = detonation;
            detonation = null;
            return spent is { } batch && time - batch.Time is >= 0 and <= 1000
                && Math.Abs(ratio - batch.Count) < .001 ? batch.Source : null;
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
