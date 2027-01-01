using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

// Debuff enhancement uses a different curve from the arts multiplier on anomaly damage.
internal sealed record StatusArts(double Total, IReadOnlyDictionary<string, double> Points)
{
    internal IReadOnlyDictionary<string, ItemAmounts>? Items { get; init; }
    internal EvidenceObject? Origins { get; init; }
    internal double Multiplier => Factor(Total);
    internal static double Factor(double points) => 1 + 2 * (points / (300 + points));
}

// One snapshot per application, shared by all affected hits in this report.
internal sealed class StatusArtsIndex(IReadOnlyList<EvidenceObject> windows, bool itemDetails = false)
{
    private readonly Dictionary<int, StatusArts?> cache = [];
    private readonly Lazy<TemporalCandidates<EvidenceObject>> buffs = new(() =>
        new(windows.Where(w => HasArts(w.Get("zone_effects")) || HasArts(w.Get("dynamic_effects")))
            .Select((w, i) => new TemporalCandidates<EvidenceObject>.Entry((long)Number(w, "start_ts_ms"), i,
                (long)Number(w, "end_ts_ms"), w))));

    private static bool HasArts(EvidenceValue rows) => rows is EvidenceArray array &&
        array.Items.Any(v => v is EvidenceObject row && Text(row, "zone") == "arts_strength");

    internal static bool Applies(string key, string zone) => (key, zone) switch
    {
        (Fracture or Conduct or "buff_common_pulse_cryst_triggered" or "buff_common_pulse_fire_triggered"
            or "buff_common_pulse_natural_triggered", "vuln_taken") => true,
        (ForcedCorrosion or "buff_common_natural_fire_triggered" or "buff_common_natural_cryst_triggered"
            or "buff_common_natural_pulse_triggered", "res") => true,
        _ => false,
    };

    internal StatusArts? At(EvidenceObject status, EffectStackPolicy? policy)
    {
        var line = (int)Number(status, "start_line_no");
        if (line > 0 && cache.TryGetValue(line, out var saved)) return saved;
        var result = Resolve(status, line, policy);
        if (line > 0) cache[line] = result;
        return result;
    }

    private StatusArts? Resolve(EvidenceObject status, int line, EffectStackPolicy? policy)
    {
        var provider = Text(status, "source_character_key");
        if (status.Get("snapshot_update") is EvidenceBoolean { Value: true })
        {
            // A parameter refresh must not sample the caster's current buffs again.
            if (status.Get("uid") is EvidenceNull || line <= 0) return null;
            var original = windows.Where(w => w.Get("uid") == status.Get("uid")
                && w.Get("target_actor_id") == status.Get("target_actor_id")
                && w.Get("event_key") == status.Get("event_key") && w.Get("source_character_key") == status.Get("source_character_key")
                && w.Get("snapshot_update") is not EvidenceBoolean { Value: true }
                && Number(w, "start_line_no") < line).MaxBy(w => Number(w, "start_line_no"));
            return original == null ? null : At(original, policy);
        }
        var points = new Dictionary<string, double>(StringComparer.Ordinal);
        Dictionary<string, ItemAmounts>? items = null;
        var own = Number(status, "source_static_arts_strength");
        var staticItems = ItemAmounts.Read(status.Get("_static_arts_items")).Within(own);
        if (staticItems.Total > 0) (items ??= [])[provider] = staticItems;
        Dictionary<string, Dictionary<string, double>>? origins = null;
        if (itemDetails)
            foreach (var (term, value) in staticItems.Terms)
                SkillGains.Credit(origins ??= [], provider, SkillGains.Id("", "", "arts_strength", term), value);
        if (own > 0) points[provider] = own;
        var time = (long)Number(status, "start_ts_ms");
        var actor = Text(status, "source_actor_id");
        var candidates = buffs.Value.At(time).Where(w =>
            Text(w, "target_character_key") == provider &&
            (actor.Length == 0 || Text(w, "target_actor_id") is "" || Text(w, "target_actor_id") == actor)).ToArray();
        if (candidates.Length > 0 && policy != null)
        {
            var recipient = BuffEvidence.Object(("character_key", new EvidenceText(provider)), ("source_actor_id", status.Get("source_actor_id")));
            var active = EffectStackSelection.Select(recipient, candidates, new(time, line), policy);
            if (active.UnresolvedZones.Contains("arts_strength")) return null;
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (var (i, effects) in active.EffectsAtHit)
            {
                var giver = Text(candidates[i], "source_character_key");
                if (giver.Length == 0 || effects.Count == 0) continue;
                if (Text(candidates[i], "uid") is { Length: > 0 } uid && !seen.Add(uid)) continue;
                foreach (var effect in effects.OfType<EvidenceObject>())
                {
                    if (Text(effect, "zone") != "arts_strength" || Number(effect, "rate") <= 0 ||
                        giver != provider && effect.Get("external_rdps_allowed") is not EvidenceBoolean { Value: true } ||
                        EffectConditions.Failure(effect, recipient) is { Fields.Count: > 0 }) continue;
                    var rate = Number(effect, "rate");
                    points[giver] = points.GetValueOrDefault(giver) + rate;
                    var key = Text(candidates[i], "event_key");
                    var kind = GainPlan.ItemFromBuff(key);
                    var term = itemDetails ? ItemTerm.Trigger(kind, effect, "arts_strength", key) : default;
                    if (itemDetails)
                        SkillGains.Credit(origins ??= [], giver,
                            SkillGains.Id(key, SkillGains.Origin(candidates[i]), "arts_strength", term), rate);
                    if (kind != ItemGain.None)
                        (items ??= [])[giver] = items.GetValueOrDefault(giver).Add(kind, rate, term);
                }
            }
        }
        var total = points.Values.Sum();
        return total > 0 && double.IsFinite(total) ? new(total, points) { Items = items, Origins = origins == null ? null : SkillGains.ExportOwners(origins) } : null;
    }
}
