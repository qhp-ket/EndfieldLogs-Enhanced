using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// EnhanceAndRefresh. One grant can represent several consumed layers and its
// packet can be on either side of the enemy's consumption record.
internal sealed class DaPanTalent(ResourceClock clock)
{
    internal const string Actor = "chr_0018_dapan", Key = "buff_" + Actor + "_talent_0_dmg_up";
    private List<Origin> stacks = [];
    private List<Origin?> batch = [];
    private double time = double.NaN, rate, until;
    private bool granted;
    private int line;

    private void Advance(double next)
    {
        if (next == time) return;
        time = next;
        batch.Clear();
        granted = false;
    }

    internal void Observe(EvidenceObject row, ResourceProvenance book)
    {
        if (Text(row, "source_character_key") != Actor) return;
        Advance(clock.Time(row));
        var bb = row.Get("bb_values") as EvidenceObject;
        if (Text(row, "event_key") == Key)
        {
            var value = Number(bb, "dmg_up");
            if (Math.Abs(value - .04) > 1e-6 && Math.Abs(value - .06) > 1e-6) return;
            if (time >= until || value != rate) stacks.Clear();
            rate = value;
            granted = true;
            line = (int)Number(row, "line_no");
            until = clock.End(row);
            if (until == 0) until = time + 10000;
        }
        else
        {
            var count = Layers(Number(bb, "count"));
            if (count is < 1 or > 4) return;
            var source = book.Effect((int)Number(row, "line_no"));
            for (var i = 0; i < count; i++) batch.Add(source);
        }
        if (!granted || batch.Count == 0) return;
        var mix = Origin.Mix(batch.Select(x => (x, 1d / batch.Count)).ToArray());
        for (int i = 0; i < batch.Count; i++) LayerHistory.Refresh(stacks, 4, mix with { });
        batch.Clear();
    }

    internal (double Fraction, Origin Source, int Line)? Bonus(EvidenceObject hit)
    {
        var factor = Number(hit, "_resource_damage_factor");
        var total = rate * stacks.Count;
        if (total <= 0 || factor + 1e-6 < 1 + total || clock.Time(hit) >= until) return null;
        return (total / factor, Origin.Pool(stacks, stacks.Count) with { Spends = stacks.ToArray() }, line);
    }

    internal DaPanTalent Fork()
    {
        var copy = (DaPanTalent)MemberwiseClone();
        copy.stacks = new(stacks);
        copy.batch = new(batch);
        return copy;
    }
}
