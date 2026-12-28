using System.Numerics;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.Capture;

// AttributeMetaTable 44, icon_ultimate_sp_gain_scalar. The final value already
// includes the base 1.0. It affects how quickly the gauge fills, never its cost.
internal sealed class UltimateEfficiency
{
    private const int Attribute = 44;
    private Dictionary<string, double?> values = [];
    public IReadOnlyDictionary<string, double?> Snapshot => values;

    public void Reset() => values = [];

    public void Scene(IReadOnlyDictionary<string, object?> payload)
    {
        Reset();
        if (payload.GetValueOrDefault("char_list") is not IEnumerable<IReadOnlyDictionary<string, object?>> squad) return;
        foreach (var member in squad)
        {
            if (BattleId(member) is not { } id) continue;
            values[id] = Read(member);
        }
    }

    public void Sync(IReadOnlyDictionary<string, object?> payload)
    {
        if (BattleId(payload) is not { } id || !values.TryGetValue(id, out var current) ||
            Read(payload) is not double next || current == next) return;
        // A visual worker can still be reading the last published calibration.
        values = new(values, StringComparer.Ordinal) { [id] = next };
    }

    private static string? BattleId(IReadOnlyDictionary<string, object?> payload) =>
        payload.GetValueOrDefault("battle_inst_id") is BigInteger id && id > 0 ? TraceData.I(id) : null;

    private static double? Read(IReadOnlyDictionary<string, object?> payload)
    {
        if (payload.GetValueOrDefault("attrs") is not IEnumerable<IReadOnlyDictionary<string, object?>> attrs) return null;
        foreach (var row in attrs)
            if (row.GetValueOrDefault("attr_type") is BigInteger type && type == Attribute &&
                row.GetValueOrDefault("value") is double value && double.IsFinite(value) && value >= 0)
                return value;
        return null;
    }
}
