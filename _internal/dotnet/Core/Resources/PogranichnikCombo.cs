using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// The combo reads the highest pending rank once. The spender may be a teammate
// and the slash may hit a different enemy from the one whose guard was spent.
internal sealed class PogranichnikCombo(ResourceClock clock)
{
    internal const string Actor = "chr_0029_pograni", Cast = Actor + "_combo_skill";
    internal const string Marker = "buff_" + Cast + "_count";
    internal static int Rank(string key) => key switch
    {
        Marker + "2" => 2, Marker + "3" => 3, Marker + "4" => 4, _ => 0
    };

    private sealed record Spend(string Target, Origin? Source)
    {
        internal bool Confirmed { get; set; }
    }
    private sealed record Trigger(EvidenceObject Row, Spend? Spend);
    private Dictionary<(string Owner, int Rank), Trigger> pending = [];
    private Dictionary<int, Spend?> spent = [];
    private Dictionary<string, Spend> awaitingHit = [];
    private double spentAt;
    private (string Owner, string Instance, int Rank, Origin? Source) active;

    internal void Observe(EvidenceObject row, ResourceProvenance book)
    {
        var key = Text(row, "event_key");
        var owner = Text(row, "target_actor_id");
        var time = clock.Time(row);
        if (key is Crush or Fracture or MifuKaitian.CrushCount)
        {
            var counter = key == MifuKaitian.CrushCount;
            var count = Layers(counter ? Number(row, "value") : Number(row.Get("bb_values") as EvidenceObject, "count"));
            if (count is < 2 or > 4) return;
            if (spentAt != time)
            {
                spent.Clear();
                awaitingHit.Clear();
            }
            spentAt = time;
            // Older traces may omit do_crushed. Its counter alone is insufficient:
            // require guard expiry, a matching marker and a real hit on this victim.
            var source = counter ? book.ExpiringGuard(time, count) : book.Effect((int)Number(row, "line_no"));
            var spend = new Spend(owner, source) { Confirmed = !counter };
            if (counter) awaitingHit[owner] = spend;
            else awaitingHit.Remove(owner);
            if (!spent.TryGetValue(count, out var prior) || prior?.Target == owner && key == Crush)
                spent[count] = spend;
            else spent[count] = null;
        }
        else if (Rank(key) is var rank and > 0 && Text(row, "source_character_key") == Actor)
        {
            var spend = spentAt == time && spent.Remove(rank, out var observed) ? observed : null;
            pending[(owner, rank)] = new(row, spend);
        }
        else if (key == Cast)
        {
            active = default;
            for (var level = 4; level >= 2; level--)
            {
                if (!pending.Remove((owner, level), out var trigger) || active.Rank != 0) continue;
                var marker = trigger.Row;
                if (!clock.During(marker, row)) continue;
                var duration = Number(marker, "raw_duration_ms");
                if (clock.End(marker) == 0 && time - clock.Time(marker) >= (duration > 0 ? duration : 6000)) continue;
                // The combo spends its own rank marker, independently of the earlier crush/fracture.
                active = (owner, Text(row, "skill_inst_id"), level,
                    trigger.Spend is { Confirmed: true, Source: { } source } ? source with { Units = level } : null);
            }
        }
    }

    internal void ConfirmCrush(EvidenceObject hit)
    {
        if (awaitingHit.Count != 0 && Number(hit, "action_id") == 3 && clock.Time(hit) == spentAt &&
            awaitingHit.Remove(Text(hit, "target_actor_id"), out var spend))
            spend.Confirmed = true;
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        if (active.Source == null || Text(hit, "skill_key") != Cast ||
            active.Instance is "" or "unknown" or "0" || Text(hit, "event_inst_id") != active.Instance ||
            Text(hit, "event_owner_id") != active.Owner) return null;
        // All branches retain the same first slash, including the zero-marker fallback.
        return (active.Rank, Number(hit, "action_id")) switch
        {
            (2, 177) or (3, 154 or 161) or (4, 131 or 138) => active.Source,
            _ => null
        };
    }

    internal PogranichnikCombo Fork()
    {
        var copy = (PogranichnikCombo)MemberwiseClone();
        // A counter and its pending slash can refer to the same mutable proof.
        Dictionary<Spend, Spend> cloned = new(ReferenceEqualityComparer.Instance);
        Spend? CopySpend(Spend? spend)
        {
            if (spend is null) return null;
            if (!cloned.TryGetValue(spend, out var result)) cloned[spend] = result = spend with { };
            return result;
        }
        copy.pending = pending.ToDictionary(p => p.Key, p => p.Value with { Spend = CopySpend(p.Value.Spend) });
        copy.spent = spent.ToDictionary(p => p.Key, p => CopySpend(p.Value));
        copy.awaitingHit = awaitingHit.ToDictionary(p => p.Key, p => CopySpend(p.Value)!);
        return copy;
    }
}
