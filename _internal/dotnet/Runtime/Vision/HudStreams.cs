using EndfieldLogs.Core.Resources;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.Vision;

[Flags]
public enum HudModules { None = 0, Combo = 1, Ultimate = 2, Resources = 4, Buffs = 8, Vision = Combo | Ultimate | Resources }

public static class HudStreams
{
    // A modifier on analysis_summary, not an additional snapshot channel.
    public const string Attribution = "resource_attribution";
    public static readonly IReadOnlyDictionary<AttributionViews, string> Modifiers =
        AttributionView.Alternatives.ToDictionary(view => view, view => view.Prefix() + "_attribution");

    public static AttributionViews Demand(Func<string, bool> includes)
    {
        var views = AttributionViews.Ordinary;
        foreach (var (view, key) in Modifiers)
            if (includes(key)) views |= view;
        return views;
    }

    public const string Combo = "combo_snapshot", Ultimate = "ultimate_snapshot",
        Resources = "resource_snapshot", Buffs = "buff_duration_snapshot";

    public static HudModules Module(string type) => type switch
    {
        Combo => HudModules.Combo, Ultimate => HudModules.Ultimate, Resources => HudModules.Resources,
        Buffs => HudModules.Buffs, _ => HudModules.None,
    };

    public static IEnumerable<string> Names(HudModules modules)
    {
        if ((modules & HudModules.Combo) != 0) yield return Combo;
        if ((modules & HudModules.Ultimate) != 0) yield return Ultimate;
        if ((modules & HudModules.Resources) != 0) yield return Resources;
        if ((modules & HudModules.Buffs) != 0) yield return Buffs;
    }

    public static HudModules Requested(IEnumerable<string> streams)
    {
        HudModules result = HudModules.None;
        foreach (var type in streams) result |= Module(type);
        return result;
    }
}

// Only the last changed snapshot survives until the owner drains it. Callers serialize access.
internal sealed class HudMailbox
{
    private readonly string stream = Guid.NewGuid().ToString("N");
    private readonly Dictionary<string, EvidenceObject> previous = [];
    private readonly Dictionary<string, EvidenceObject> pending = [];
    private long sequence;
    public long Epoch { get; private set; }

    public bool Post(string type, EvidenceObject snapshot)
    {
        if (previous.TryGetValue(type, out var last) && EvidenceJson.PythonEquals(last, snapshot)) return false;
        previous[type] = snapshot;
        pending[type] = TraceData.Make(("type", type), ("schema_version", 1), ("stream_id", stream),
            ("sequence", ++sequence), ("epoch", Epoch), ("snapshot", snapshot), ("source", type == HudStreams.Buffs ? "capture" : "vision"));
        return true;
    }

    public EvidenceObject[] Drain()
    {
        if (pending.Count == 0) return [];
        var messages = pending.Values.ToArray(); pending.Clear(); return messages;
    }

    public void Forget(string type) { previous.Remove(type); pending.Remove(type); }
    public void Reset() { Epoch++; previous.Clear(); pending.Clear(); }
}
