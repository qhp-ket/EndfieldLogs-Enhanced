using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// The combo reads the attachment count, then optionally adds one rank for
// existing conduction. The resulting rank is not the number of layers spent.
internal readonly record struct ConductionInputs(int Layers, bool Upgraded);

internal sealed class ConductionSignals(ResourceClock clock = default)
{
    internal const string MingheRank = "minghe_pre_cap_rank";
    internal const string Pelica = "chr_0004_pelica";
    internal const string PulseBurst = "buff_common_pulse_pulse_triggered";
    private (double Time, string Instance, int Count)? read;
    private bool upgraded;
    private (double Time, int Rank)? minghe;

    internal ConductionInputs? Observe(EvidenceObject row)
    {
        var time = clock.Time(row);
        switch (Text(row, "event_key"))
        {
            case MingheRank:
                minghe = (time, Layers(Number(row, "value")));
                break;
            case Conduct when Text(row, "source_character_key") == Minghe && minghe is { } skill:
                minghe = null;
                // Action 44 includes the guaranteed level, before action 47 caps it.
                if (time == skill.Time && skill.Rank is >= 1 and <= 5 &&
                    Number(row.Get("bb_values") as EvidenceObject, "count") == Math.Min(4, skill.Rank))
                    return new(skill.Rank - 1, false);
                break;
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

    internal ConductionSignals Fork() => (ConductionSignals)MemberwiseClone();
}
