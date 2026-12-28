using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// The combo reads the attachment count, then optionally adds one rank for
// existing conduction. The resulting rank is not the number of layers spent.
internal readonly record struct ConductionInputs(int Layers, bool Upgraded)
{
    internal Origin WithPrevious(Origin source, Origin? previous)
    {
        if (!Upgraded || Layers >= 4) return source;
        var vote = 1d / (source.Owners.Length + 1);
        return Origin.Mix((source, 1 - vote), (previous, vote));
    }
}

internal sealed class QingtingConduction
{
    internal const string Pelica = "chr_0004_pelica";
    internal const string PulseBurst = "buff_common_pulse_pulse_triggered";
    private (double Time, string Instance, int Count)? read;
    private bool upgraded;

    internal ConductionInputs? Observe(EvidenceObject row)
    {
        var time = Number(row, "ts_ms");
        switch (Text(row, "event_key"))
        {
            case Qingting.Conversion:
                read = (time, Text(row, "target_actor_id"), Layers(Number(row, "value")));
                upgraded = false;
                break;
            case Qingting.Upgrade when read is { } prior && prior.Time == time &&
                prior.Instance == Text(row, "target_actor_id") && Number(row, "value") == prior.Count + 1:
                upgraded = true;
                break;
            case Conduct when Text(row, "source_character_key") == Qingting.Actor && read is { } input:
                read = null;
                var rank = Number(row.Get("bb_values") as EvidenceObject, "count");
                if (time == input.Time && input.Count is >= 1 and <= 4 &&
                    rank == Math.Min(4, input.Count + (upgraded ? 1 : 0)))
                    return new(input.Count, upgraded);
                break;
        }
        return null;
    }
}
