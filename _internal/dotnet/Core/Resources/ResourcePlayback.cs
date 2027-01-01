using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// A resolution borrows the live status books only until the next hit.
internal readonly record struct ResourceResolution(Origin? Direct, (double Fraction, Origin Source, int Line)? Potential,
    ResourceProvenance? Target, SpecialResources? Special)
{
    private (int Line, Origin Source)[]? Captured { get; init; }

    internal Origin? Effect(int line)
    {
        if (Captured != null)
            foreach (var item in Captured)
                if (item.Line == line) return item.Source;
        return Target?.Effect(line) ?? Special?.Effect(line);
    }

    // The self-buff projection can settle a status absent from the ordinary
    // payout. Keep both sets of candidate lines, never the live mutable books.
    internal ResourceResolution Capture(EvidenceObject hit, ResourceTimeline timeline)
    {
        List<(int Line, Origin Source)>? origins = null;
        var plan = hit.Get("_gain_plan") as EvidenceObject;
        foreach (var rows in new[] { hit.Get("_resource_effects"), plan?.Get("statuses") })
        {
            if (rows is not EvidenceArray array) continue;
            foreach (var value in array.Items)
            {
                if (value is not EvidenceObject row) continue;
                var line = timeline.Instances.Original((int)Number(row, "line"));
                if (Effect(line) is not { } source) continue;
                origins ??= [];
                if (!origins.Contains((line, source))) origins.Add((line, source));
            }
        }
        return new(Direct, Potential, null, null) { Captured = origins?.ToArray() };
    }
}

internal sealed class ResourcePlayback(ResourceWeights weights, ResourceClock clock)
{
    private SpecialResources special = new(weights, clock);
    private Dictionary<string, ResourceProvenance> targets = new(StringComparer.Ordinal);
    private int session, cursor;
    internal int Position => cursor;
    internal int LastOrder { get; private set; } = int.MinValue;

    // Immutable observations, weights and origins can be shared. Mutable stacks,
    // pending triggers and pointers to a target's stocks belong to one playback.
    internal ResourcePlayback Fork()
    {
        var copy = (ResourcePlayback)MemberwiseClone();
        copy.targets = targets.ToDictionary(p => p.Key, p => p.Value.Fork(), StringComparer.Ordinal);
        copy.special = special.Fork(copy.targets);
        return copy;
    }

    private void Enter(double line)
    {
        var next = clock.Session(line);
        if (next == 0 || next == session) return;
        if (session != 0)
        {
            special = new(weights, clock);
            targets.Clear();
        }
        session = next;
    }

    internal ResourceResolution Reach(EvidenceObject hit, ResourceTimeline timeline)
    {
        var hitLine = Number(hit, "line_no");
        var hitOrder = clock.Order(hitLine);
        while (cursor < timeline.Count && timeline[cursor].Order < hitOrder)
        {
            var (_, eventLine, row, end, _, _) = timeline[cursor++];
            Enter(eventLine);
            special.SettleFlame(end ? clock.End(row) : clock.Time(row), targets);
            var id = Text(row, "target_actor_id");
            if (!targets.TryGetValue(id, out var book)) targets[id] = book = new(weights, clock);
            if (row.Get("attachment") is EvidenceText && row.Get("remaining_layers") is EvidenceInteger)
            {
                special.Reduce(row, book);
                continue;
            }
            if (end)
            {
                special.Detach(row, book);
                continue;
            }
            var conversion = special.Observe(row, book);
            book.Observe(row, conversion);
            special.After(row, book);
        }
        Enter(hitLine);
        special.SettleFlame(clock.Time(hit), targets);
        targets.TryGetValue(Text(hit, "target_actor_id"), out var ledger);
        var direct = special.Direct(hit, ledger);
        var potential = special.PersonalBonus(hit);
        LastOrder = hitOrder;
        return new(direct, potential, ledger, special);
    }
}
