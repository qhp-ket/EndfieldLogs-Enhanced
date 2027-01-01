using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class PulsePotential(ResourceClock clock = default)
{
    internal const string Key = "buff_chr_0037_minghe_potential_3";
    private sealed record BonusStack(double Time, double End, double Rate, int Line, string Uid)
    {
        internal Origin? Layer;
    }
    private List<BonusStack> stacks = [];
    private Queue<Origin> pending = [];
    private double stamp = -1;

    private void Advance(double time)
    {
        if (time != stamp) pending.Clear();
        stamp = time;
    }

    // A self buff and the corresponding enemy consumption can arrive in either order.
    internal void Register(double time, Origin layers)
    {
        Advance(time);
        // Action 39 grants the entire batch at once. Each surviving buff instance
        // carries the same mix, even when only part of the batch remains active.
        for (var i = 0; i < layers.Owners.Length; i++) pending.Enqueue(layers with { Units = 1 });
        foreach (var stack in stacks)
            if (stack.Time == time && stack.Layer == null && pending.TryDequeue(out var layer)) stack.Layer = layer;
    }

    internal void Observe(EvidenceObject row)
    {
        if (Text(row,"event_key") != Key || Text(row,"source_character_key") != Minghe) return;
        var time = clock.Time(row);
        Advance(time);
        var bb = row.Get("bb_values") as EvidenceObject;
        var rate = Number(bb,"adddamage");
        var uid = Text(row,"uid");
        var end = clock.End(row);
        var duration = Number(row, "raw_duration_ms");
        if (end == 0) end = time + (duration > 0 ? duration : 1000 * Number(bb,"duration"));
        // A snapshot can supply a later removal for the same instance. It
        // never consumes another pending source or creates a new timed stack.
        var index = uid.Length > 0 ? stacks.FindIndex(s => s.Uid == uid) : -1;
        if (row.Get("snapshot_update") is EvidenceBoolean { Value: true } || index >= 0)
        {
            if (index >= 0 && clock.End(row) > 0) stacks[index] = stacks[index] with { End = end };
            return;
        }
        stacks.RemoveAll(s => s.End <= time);
        // An unmatched observation at the cap cannot evict a live instance.
        if (stacks.Count == 6 && uid.Length == 0) return;
        if (stacks.Count == 6) stacks.RemoveAt(0);
        stacks.Add(new(time,end,rate,(int)Number(row,"line_no"),uid) { Layer = pending.TryDequeue(out var next) ? next : null });
    }

    internal (double Fraction, Origin Source, int Line)? Bonus(EvidenceObject hit)
    {
        var factor = Number(hit,"_resource_damage_factor");
        if (Text(hit,"character_key") != Minghe || factor <= 1 || stacks.Count == 0) return null;
        var time = clock.Time(hit);
        var active = stacks.Where(s => s.Time <= time && s.End > time && s.Rate > 0).ToArray();
        var rate = active.Sum(x => x.Rate);
        if (rate <= 0 || factor + 1e-6 < 1 + rate) return null;
        var origin = Origin.Mix(active.Select(s => (s.Layer, s.Rate / rate)).ToArray());
        return (rate / factor, origin with { Spends = active.Select(s => s.Layer).ToArray() }, active[0].Line);
    }

    internal PulsePotential Fork()
    {
        var copy = (PulsePotential)MemberwiseClone();
        copy.pending = new(pending);
        copy.stacks = stacks.Select(entry => entry with { }).ToList();
        return copy;
    }
}
