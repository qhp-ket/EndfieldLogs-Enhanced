using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class PulsePotential
{
    internal const string Key = "buff_chr_0037_minghe_potential_3";
    private sealed record BonusStack(double Time, double End, double Rate, int Line, string Uid)
    {
        internal Origin? Layer;
    }
    private readonly List<BonusStack> stacks = [];
    private readonly Queue<Origin> pending = [];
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
        for (var i = 0; i < layers.Owners.Length; i++) pending.Enqueue(layers);
        foreach (var stack in stacks)
            if (stack.Time == time && stack.Layer == null && pending.TryDequeue(out var layer)) stack.Layer = layer;
    }

    internal void Observe(EvidenceObject row)
    {
        if (Text(row,"event_key") != Key || Text(row,"source_character_key") != Minghe) return;
        var time = Number(row, "ts_ms");
        Advance(time);
        var bb = row.Get("bb_values") as EvidenceObject;
        var rate = Number(bb,"adddamage");
        var uid = Text(row,"uid");
        var end = Number(row,"end_ts_ms");
        if (end == 0) end = time + 1000 * Number(bb,"duration");
        stacks.RemoveAll(s => s.End <= time);
        if (uid != "" && stacks.Any(s => s.Uid == uid)) return;
        // An unmatched observation at the cap cannot evict a live instance.
        if (stacks.Count == 6 && uid.Length == 0) return;
        if (stacks.Count == 6) stacks.RemoveAt(0);
        stacks.Add(new(time,end,rate,(int)Number(row,"line_no"),uid) { Layer = pending.TryDequeue(out var next) ? next : null });
    }

    internal (double Fraction, Origin Source, int Line)? Bonus(EvidenceObject hit)
    {
        var factor = Number(hit,"_resource_damage_factor");
        if (Text(hit,"character_key") != Minghe || factor <= 1 || stacks.Count == 0) return null;
        var time = Number(hit,"ts_ms");
        var active = stacks.Where(s => s.Time <= time && s.End > time && s.Rate > 0).ToArray();
        var rate = active.Sum(x => x.Rate);
        if (rate <= 0 || factor + 1e-6 < 1 + rate) return null;
        return (rate / factor, Origin.Mix(active.Select(s => (s.Layer, s.Rate / rate)).ToArray()), active[0].Line);
    }
}
