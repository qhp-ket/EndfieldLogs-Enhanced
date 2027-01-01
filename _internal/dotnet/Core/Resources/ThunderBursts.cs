using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// A target holds one renewable stack. A detonation becomes an independent
// area attack, even when the next target also detonates on the same tick.
internal sealed class ThunderStock
{
    internal sealed record Batch(string Uid, double Time, int Count, Origin Source)
    {
        internal Origin? Match(EvidenceObject hit, bool bound = false)
        {
            var dyn = hit.Get("dynamic_bb_values") as EvidenceObject;
            var basis = Number(dyn, "7");
            if (basis <= 0 || dyn == null) return null;
            // The game omits the unchanged ×1 write between actions 7 and 9.
            // Only a bound, independently counted one-layer charge can use it.
            if (!dyn.Fields.ContainsKey("8"))
                return bound && Count == 1 && Number(dyn, "9") > 0 ? Source : null;
            return Math.Abs(Number(dyn, "8") / basis - Count) < .001 ? Source : null;
        }
    }

    private List<Origin> layers = [];
    private double expires, end;
    private string uid = "";
    private Batch? pending;

    internal void Grant(double time, int count, Origin resource, bool spent)
    {
        if (time > (end > 0 ? end : expires))
        {
            layers.Clear();
            uid = "";
            end = 0;
        }
        expires = time + 60_000;
        // A timer renewal without new input cannot displace older providers.
        LayerHistory.Refresh(layers, 12, resource, spent ? count : Math.Min(count, 12 - layers.Count));
    }

    internal void Observe(string instance, double time, double removal, double duration)
    {
        if (instance is not ("" or "4294967295"))
        {
            uid = instance;
            if (removal > 0) end = removal;
        }
        if (duration > 0) expires = time + duration * 1000;
    }

    private Batch? Release(double time)
    {
        if (layers.Count == 0) return null;
        var batch = new Batch(uid, time, layers.Count, Origin.Pool(layers, layers.Count));
        layers.Clear();
        end = expires = 0;
        uid = "";
        return batch;
    }

    internal void Crush(double time)
    {
        if (end > 0 && end == time) pending = Release(time);
    }

    internal Batch? Bind(string instance, double time)
    {
        if (pending is { } charge && charge.Uid == instance)
        {
            pending = null;
            return charge;
        }
        // Action 4 also fires on a chain detonation without a local crush.
        return uid == instance && time <= (end > 0 ? end : expires) ? Release(time) : null;
    }

    internal Origin? LegacyHit(EvidenceObject hit, double time)
    {
        // Unbound splash damage (action 13) can belong to a different victim.
        if (hit.Get("dynamic_bb_values") is EvidenceObject bb && bb.Fields.ContainsKey("13")) return null;
        var spent = pending;
        pending = null;
        return spent != null && time - spent.Time is >= 0 and <= 1000 ? spent.Match(hit) : null;
    }

    internal ThunderStock Fork()
    {
        var copy = (ThunderStock)MemberwiseClone();
        copy.layers = new(layers);
        return copy;
    }
}

internal sealed class ThunderBursts
{
    internal const string Spawn = "minghe_thunder_spawn";
    private Dictionary<string, (string Cast, ThunderStock.Batch? Batch)> active = [];

    internal void Observe(EvidenceObject row, ResourceProvenance victim, double time)
    {
        if (Text(row, "event_key") == Spawn)
        {
            var entity = Text(row, "entity_id");
            var instance = Text(row, "uid");
            if (entity is "" or "0" or "unknown" || instance is "" or "0" or "unknown") return;
            active[entity] = ("", victim.ThunderSource?.Bind(instance, time));
        }
        else if (Text(row, "event_key") == Explosion)
        {
            var owner = Text(row, "target_actor_id");
            var cast = Text(row, "skill_inst_id");
            if (Text(row, "phase") == "start")
            {
                var source = active.GetValueOrDefault(owner);
                active[owner] = (cast, source.Cast is null or "" || source.Cast == cast ? source.Batch : null);
            }
            else if (active.TryGetValue(owner, out var binding) && cast == binding.Cast) active.Remove(owner);
        }
    }

    internal Origin? Direct(EvidenceObject hit, ResourceProvenance? victim)
    {
        if (!active.TryGetValue(Text(hit, "event_owner_id"), out var binding)) return victim?.Direct(hit);
        if (Number(hit,"action_id") != 14 || Number(hit,"damage_unit_index") != 0 ||
            binding.Cast.Length > 0 && binding.Cast != Text(hit, "event_inst_id")) return null;
        return binding.Batch?.Match(hit, bound: binding.Cast.Length > 0);
    }

    internal ThunderBursts Fork()
    {
        var copy = (ThunderBursts)MemberwiseClone();
        copy.active = new(active);
        return copy;
    }
}
