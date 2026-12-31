using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

// 殷雷 writes its layer-scaled attack coefficient at action 8, before talent 2
// multiplies it at 9. Action 13 (splash attenuation) is not part of the talent.
internal static class ThunderArts
{
    internal static double ObservedRatio(EvidenceObject hit)
    {
        if (Text(hit, "skill_key") != Explosion || Text(hit, "character_key") != Minghe ||
            Number(hit, "action_id") != 14 || hit.Get("damage_unit_index") is not EvidenceInteger unit || !unit.Value.IsZero ||
            hit.Get("dynamic_bb_values") is not EvidenceObject bb) return 0;
        // A one-layer ×1 can omit action 8. Require the same independent points check below.
        var before = Number(bb, bb.Fields.ContainsKey("8") ? "8" : "7");
        var after = Number(bb, "9");
        return before > 0 && after > before ? after / before : 0;
    }

    internal static void Resolve(HitAllocation state)
    {
        const string zone = "arts_strength";
        var points = state.SelfByZone.GetValueOrDefault(zone) +
            (state.ExternalByZone.GetValueOrDefault(zone)?.Sum(source => source.Rate) ?? 0);
        if (points > 0 && double.IsFinite(points) && !state.UnresolvedStackZones.Contains(zone))
        {
            // Talent levels 1/2, optionally multiplied by the fifth potential (×1.2).
            ReadOnlySpan<double> rates = [.004, .006, .0048, .0072];
            foreach (var rate in rates)
            {
                if (Math.Abs(1 + points * rate - state.ThunderRatio) > .0001) continue;
                state.ArtsDivisor = 1 / rate;
                state.SetArtsStrength(new(true, "minghe_thunder", "observed_thunder_multiplier", 1));
                return;
            }
        }

        // An unknown multiplier or an incomplete set of points stays in the recorded hit.
        state.SelfByZone.Remove(zone);
        state.ExternalByZone.Remove(zone);
        state.Gains?.Remove(zone);
        state.ContributorsByZone.Remove(zone);
    }
}
