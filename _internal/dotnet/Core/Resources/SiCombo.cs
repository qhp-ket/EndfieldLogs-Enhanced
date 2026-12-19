using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class SiCombo
{
    internal const string Actor = "chr_0036_jsspsi", Marker = "buff_" + Actor + "_combo_skill_layercount";
    private sealed record LayersAtTrigger(double Time, double End, Origin? Source);
    private readonly Dictionary<(string Target, double End), Origin> fallback = [];
    private readonly List<Origin> spent = [];
    private double consumedAt;
    private LayersAtTrigger? pending, active;
    private (string Instance, double Time, Origin Source)? settled;

    internal void Spent(double time, Origin layers)
    {
        if (time != consumedAt) spent.Clear();
        consumedAt = time;
        spent.Add(layers);
    }

    // Older projections can contain a timestamp without an explicit buff_end line.
    internal void RegisterFallback(string id, double end, Origin layers) => fallback[(id,end)] = layers;

    internal void Observe(EvidenceObject row)
    {
        var time = Number(row, "ts_ms");
        switch (Text(row, "event_key"))
        {
            case Marker:
                if (Text(row,"source_character_key") != Actor) break;
                foreach (var pair in fallback.Where(x => x.Key.End <= time).ToArray())
                {
                    if (pair.Key.End == time) Spent(time, pair.Value);
                    fallback.Remove(pair.Key);
                }
                var largest = spent.MaxBy(x => x.Owners.Length);
                var source = consumedAt == time && largest != null &&
                    spent.Count(x => x.Owners.Length == largest.Owners.Length) == 1 ? largest : null;
                pending = new(time, Number(row,"end_ts_ms"), source);
                spent.Clear();
                break;
            case Actor + "_combo_skill":
                active = pending;
                pending = null;
                settled = null;
                break;
        }
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        if (Text(hit,"skill_key") != Actor + "_combo_skill_abilityrange" || Number(hit,"action_id") is not (93 or 105))
            return null;
        var time = Number(hit,"ts_ms");
        var instance = Text(hit, "event_inst_id");
        // Several victims can share the same finisher. Never pay another cast from the spent stack.
        if (settled is { } prior && prior.Instance == instance && prior.Time == time) return prior.Source;
        var saved = active ?? pending;
        if (active != null) active = null;
        else pending = null;
        settled = null;
        if (saved == null || (saved.End > 0 ? time > saved.End : time - saved.Time > 10000)) return null;
        var calc = hit.Get("calc_bb_values") as EvidenceObject;
        double Read(string id, string key) => Number(calc?.Get(id) as EvidenceObject, key);
        var normal = Number(hit,"action_id") == 105;
        var count = Layers(Read(normal ? "100" : "88", "combolayer_count"));
        var extra = Read(normal ? "101" : "89", "atk_scale_count");
        var total = Read(normal ? "103" : "91", "atk_scale_count");
        if (count == 0 || extra <= 0 || total <= extra) return null;
        if (saved.Source is not { } matches || matches.Owners.Length > count) return null;
        // Virtual layers cannot increase an external provider's share.
        var origin = matches with { Fraction = extra / total * matches.Owners.Length / count };
        if (instance.Length > 0) settled = (instance, time, origin);
        return origin;
    }
}
