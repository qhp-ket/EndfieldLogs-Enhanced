using System.Collections.Immutable;
using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class ResourceProvenance(ResourceWeights? options = null, ResourceClock clock = default)
{
    private readonly ResourceWeights weights = options ?? ResourceWeights.Default;
    private sealed class Stack(string element, EvidenceObject first, double end)
    {
        internal readonly string Element = element;
        internal List<ResourceLayer> Owners = []; // one identity per generation, including unknown slots
        internal readonly string Uid = Text(first, "uid");
        internal double End = end;
        internal double EndLine = Number(first, "end_line_no");
        internal double Expires;
        // A same-element burst may have no separate attachment row. It is only
        // usable when the combo's exact counter confirms a missing layer.
        internal (double Time, ResourceLayer Source)? UnpairedPulse;
        internal Stack Fork()
        {
            var copy = (Stack)MemberwiseClone();
            copy.Owners = new(Owners);
            return copy;
        }
        internal bool Available(double time) => time <= (End > 0 ? End : Expires);
        internal Origin? Consume(int count)
        {
            if (count is < 1 or > 4 || Owners.Count > count) return null;
            return Origin.From(Owners, count);
        }
    }

    private Stack? physical, releasedGuard, spell, released;
    private Queue<ResourceLayer> reducedNatural = [];
    private double reductionTime = double.NaN;
    // A checkpoint shares unchanged mappings. Later updates copy only the paths
    // to affected instances and effects, including any re-used instance IDs.
    private ImmutableDictionary<string, (string Key, string Actor, Origin Origin, double End)>.Builder instances =
        ImmutableDictionary.CreateBuilder<string, (string, string, Origin, double)>(StringComparer.Ordinal);
    private ImmutableDictionary<int, Origin>.Builder effects = ImmutableDictionary.CreateBuilder<int, Origin>();
    internal ThunderStock? ThunderSource { get; private set; }
    internal (double Time, Origin Layers)? PulseConsumption { get; private set; }
    internal StatusConsumption Status { get; private set; } = new();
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
        return Origin.From(current.Owners);
    }

    private Stack? AtConsumption(double time) => released?.End == time ? released : spell;

    internal void ClearSpell(double time)
    {
        if (released?.End == time) released = null;
        else spell = null;
    }

    internal (double End, double EndLine, Origin Layers)? SpellSnapshot => spell is { Owners.Count: > 0 } current
        ? (current.End, current.EndLine, Origin.From(current.Owners)) : null;

    internal Origin? Attached(string element, double time) =>
        AtConsumption(time) is { } active && active.Element == element && active.Available(time) ? Origin.From(active.Owners) : null;

    internal void ClearEndedSpell(double time)
    {
        if (AtConsumption(time)?.End == time) ClearSpell(time);
    }

    internal Origin? Reduce(EvidenceObject row)
    {
        var element = Attachment(Text(row, "attachment"));
        var stack = element == "physical" ? physical : spell;
        var remaining = Layers(Number(row, "remaining_layers"));
        var time = clock.Time(row);
        if (element == null || stack == null || stack.Element != element || stack.Uid != Text(row, "uid") ||
            remaining == 0 || !stack.Available(time) || remaining >= stack.Owners.Count) return null;
        if (reductionTime != time) { reducedNatural.Clear(); reductionTime = time; }
        // The consuming action can precede or follow its counter update. Reconcile
        // against the absolute count so it cannot remove the same layer twice.
        var count = stack.Owners.Count - remaining;
        // An absolute counter can also repair a missed reduction. Only the
        // confirmed delta belongs to the current consumer.
        var delta = Layers(Number(row, "reduce_layer"));
        if (delta > 0 && count > delta)
        {
            stack.Owners.RemoveRange(0, count - delta);
            count = delta;
        }
        var removed = stack.Owners.GetRange(0, count).ToArray();
        stack.Owners.RemoveRange(0, count);
        if (element == "natural")
            foreach (var owner in removed) reducedNatural.Enqueue(owner);
        return Origin.From(removed);
    }

    internal bool HasActiveFire(double time) =>
        spell is { Element: "fire", Owners.Count: > 0 } active && active.End != time && active.Available(time);

    internal Origin? TakePartialFire(double time, int count)
    {
        if (count < 1 || !HasActiveFire(time) || spell!.Owners.Count <= count) return null;
        var owners = spell.Owners.GetRange(0, count);
        spell.Owners.RemoveRange(0, count);
        return Origin.From(owners);
    }

    internal Origin? TakeNatural(double time)
    {
        if (reductionTime == time && reducedNatural.TryDequeue(out var consumed)) return Origin.Single(consumed);
        if (AtConsumption(time) is not { Element: "natural" } active || !active.Available(time) || active.Owners.Count == 0) return null;
        var owner = active.Owners[0];
        active.Owners.RemoveAt(0);
        if (active.Owners.Count == 0) ClearSpell(time);
        return Origin.Single(owner);
    }
    private (double Time, string Actor, string School, string Element, string Key, Origin Origin)? reaction;
    private CorrosionConversion? corrosion;
    private LastRiteTalent? lastRite;
    private (double Time, Origin Source)? freezeResource;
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
        var time = clock.Time(row);
        var actor = Text(row, "source_character_key");
        var skill = Origin.SkillOf(row);
        var uid = Text(row, "uid");
        var bb = row.Get("bb_values") as EvidenceObject;
        var end = clock.End(row);
        if (key is LastRiteTalent.Key or LastRiteTalent.Child)
        {
            if (actor != LastRiteTalent.Actor) return;
            var ending = AtConsumption(time) is { } current && current.End == time
                ? current.Consume(current.Owners.Count) : null;
            if ((lastRite ??= new()).Observe(row, time, ending) is { } vulnerability)
                effects[(int)Number(row, "line_no")] = vulnerability;
            return;
        }
        if (key is CorrosionConversion.Wrapper or CorrosionConversion.Alias or CorrosionConversion.Physical or CorrosionConversion.Spell)
        {
            if (actor == CorrosionConversion.Actor) corrosion?.Observe(row, effects);
            return;
        }
        if (Attachment(key) is { } element)
        {
            ref var stack = ref (element == "physical" ? ref physical : ref spell);
            var snapshot = row.Get("snapshot_update") is EvidenceBoolean { Value: true };
            if (stack != null && uid != "" && uid == stack.Uid && element == stack.Element &&
                (snapshot || stack.Available(time)))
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
            if (snapshot) return;
            // A forced freeze has already consumed its batch. Its damage can
            // follow a replacement attachment within the same game tick.
            if (element != "physical") reaction = null;
            if (stack is null || element != stack.Element || uid != "" || !stack.Available(time))
                stack = new(element, row, end);
            if (stack.UnpairedPulse is { } unpaired && unpaired.Time == time && unpaired.Source.Actor == actor) stack.UnpairedPulse = null;
            // EnhanceAndRefresh renews the entire stack even at the cap.
            var durationMs = Number(row, "raw_duration_ms");
            if (durationMs <= 0) durationMs = Number(bb, "duration") * 1000;
            stack.Expires = time + (durationMs > 0 ? durationMs : 20_000);
            LayerHistory.Refresh(stack.Owners, 4, new ResourceLayer(actor, skill));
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
            pulse.UnpairedPulse = pulse.UnpairedPulse == null ? (time, new(actor, skill)) : (-1, default);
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
            if (key == Crush) ThunderSource?.Crush(time);
        }
        else if (key is Frozen or FrozenMarker)
        {
            // The reaction helper can end before the actual freeze. Carry its source
            // into the status that is removed by a subsequent physical break.
            if (freezeResource is { } cold && cold.Time == time && end > time)
            {
                Status.Freeze(end, cold.Source, key == Frozen ? uid : null);
            }
        }
        else if (key == Shatter) origin = Status.Shatter(time);
        else if (Reaction(key) is { } school)
        {
            string? reactionElement = null;
            var spentAttachment = false;
            var direct = DirectSource(row);
            var yvonne = school == "cryst" && actor == "chr_0017_yvonne";
            if (direct == null && AtConsumption(time) is { } active && active.End == time &&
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
                        active.Owners.Add(burst.Source);
                }
                origin = active.Consume(forced || consumed > 0 ? consumed : active.Owners.Count);
                spentAttachment = origin != null;
                if (actor == LastRiteTalent.Actor && origin != null)
                    (lastRite ??= new()).Spent(time, origin);

                ClearSpell(time);
                reaction = origin is null ? null : (time, actor, school, active.Element, key, origin);
            }
            else if (direct == null && reaction is { } prior && prior.Time == time && prior.Actor == actor &&
                     prior.School == school && prior.Key != key)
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
                "buff_common_natural_pulse_triggered" or ForcedCorrosion)
                (corrosion ??= new(clock)).Register(end, actor, origin, weights, direct, skill);
            if (key is "buff_common_fire_cryst_triggered" or "buff_common_fire_natural_triggered" or "buff_common_fire_pulse_triggered" ||
                key == MoltenFlame.Burn && direct != null)
            {
                var burning = direct ?? weights.Convert(origin, actor, false, skill);
                Status.Burning = burning != null && end > time ? (end, burning) : null;
            }
            if (school == "cryst")
            {
                var converted = key == ForcedFreeze || yvonne && (reactionElement == "cryst" ||
                    Text(row, "source_skill_key") == "chr_0017_yvonne_normal_skill_projhit");
                var source = direct ?? weights.Convert(origin, actor, converted, skill);
                freezeResource = source != null ? (time, source) : null;
                Status.Freeze(end, source, "");
            }
            if (key is Conduct or "buff_common_pulse_cryst_triggered" or "buff_common_pulse_fire_triggered"
                or "buff_common_pulse_natural_triggered" && count is >= 1 and <= 4)
            {
                if (conversion is { Layers: > 0 } inputs && origin == null)
                {
                    // The skill read the stack, but this recording missed the
                    // applications. Its converter vote still has a known denominator.
                    origin = new(Enumerable.Repeat("", inputs.Layers).ToArray());
                    reactionElement = "pulse";
                    spentAttachment = true;
                }
                var forced = key == Conduct && actor == Minghe && reactionElement is null or "pulse";
                // Minghe supplies a native level independently of the optional conversion
                // credit. Neither changes the observed rank, status payout or potential stacks.
                var converted = weights.Convert(origin, actor, SkillConduction(row, reactionElement), skill);
                var resource = direct ?? (forced
                    ? Origin.WithIndependentLevel(converted, count, Origin.Single(new(actor, skill)))
                    : converted ?? new Origin([""]));
                if (conversion is { Upgraded: true })
                {
                    var previous = Conduction is { } priorStatus && priorStatus.End == time ? priorStatus.Source : null;
                    resource = Origin.WithIndependentLevel(converted, count, previous);
                    origin = Origin.WithIndependentLevel(origin, count, previous);
                }
                Status.Conduction = (end, count, resource with { Units = count });
                if (actor == Minghe && row.Get("snapshot_update") is not EvidenceBoolean { Value: true })
                    (ThunderSource ??= new()).Grant(time, count, resource, spentAttachment);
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
            ThunderSource?.Observe(uid, time, end, Number(bb, "duration"));

        if (origin is null || actor.Length == 0) return;
        if (uid != "") instances[uid] = (key, actor, origin, end);
        effects[(int)Number(row, "line_no")] = origin;
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        var key = Text(hit, "skill_key");
        var actor = Text(hit, "character_key");
        var time = clock.Time(hit);
        if (key == CorrosionConversion.Skill && actor == CorrosionConversion.Actor) corrosion?.Confirm(hit, effects);
        if (Status.Direct(hit, actor, key, time) is { } spentStatus) return spentStatus;
        if (key is Crush or Fracture or Shatter || Reaction(key) != null)
        {
            if (instances.TryGetValue(Text(hit, "event_inst_id"), out var instance)
                && instance.Key == key && instance.Actor == actor && (instance.End == 0 || time <= instance.End))
                return instance.Origin;
            return null;
        }
        if (key == Explosion && actor == Minghe) return ThunderSource?.LegacyHit(hit, time);
        var stack = AtConsumption(time);
        if (frozen is { } saved && saved.Time == time && saved.Actor == actor) stack = saved.Stack;
        if (stack == null || stack.End != time) return null;
        var (count, fraction) = Enhancement(hit, stack.Element, stack.Owners.Count);
        if (count == 0) return null;
        if (stack == AtConsumption(time)) ClearSpell(time);
        frozen = null;
        if (stack.Consume(count) is not { } owners) return null;
        if (actor == LastRiteTalent.Actor) (lastRite ??= new()).Spent(time, owners);

        return owners with { Fraction = fraction };
    }

    internal ResourceProvenance Fork()
    {
        var copy = (ResourceProvenance)MemberwiseClone();
        copy.reducedNatural = new(reducedNatural);
        copy.instances = instances.ToImmutable().ToBuilder();
        copy.effects = effects.ToImmutable().ToBuilder();
        copy.physical = physical?.Fork();
        copy.releasedGuard = releasedGuard?.Fork();
        copy.spell = spell?.Fork();
        copy.released = released?.Fork();
        if (frozen is { } marker)
            copy.frozen = (marker.Time, marker.Actor, ReferenceEquals(marker.Stack, spell) ? copy.spell! :
                ReferenceEquals(marker.Stack, released) ? copy.released! : marker.Stack.Fork());
        copy.Status = Status.Fork();
        copy.ThunderSource = ThunderSource?.Fork();
        copy.corrosion = corrosion?.Fork();
        copy.lastRite = lastRite?.Fork();
        return copy;
    }
}
