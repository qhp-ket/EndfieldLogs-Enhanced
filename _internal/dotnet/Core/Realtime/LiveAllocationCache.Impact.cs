using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;

namespace EndfieldLogs.Core.Realtime;

public sealed partial class LiveAllocationCache
{
    private readonly DependencyImpact impact = new();
    private int independentLimit;
    internal long IndependentReuses { get; private set; }

    // Mirror the allocator's lookups. Conditions use both sides, resistance uses
    // the defender instance and affine attack can refer to a separate BUFF uid.
    // Arts can enhance another actor's status and enable uncertainty is global.
    private sealed class DependencyImpact
    {
        private readonly Dictionary<string, EvidenceValue> targets = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EvidenceValue> actors = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EvidenceValue> instances = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EvidenceValue> arts = new(StringComparer.Ordinal);
        private readonly List<(EvidenceValue Start, EvidenceInteger Sequence)> enable = [];
        private EvidenceValue global = PositiveInfinity;

        internal void Reset()
        {
            arts.Clear();
            enable.Clear();
            targets.Clear();
            actors.Clear();
            instances.Clear();
            global = PositiveInfinity;
        }

        internal void All() => global = NegativeInfinity;

        private static string Key(EvidenceValue value) => CatalogValues.Truth(value) ? CatalogValues.Text(value) : "";
        private static bool Arts(EvidenceValue value) => value is EvidenceArray rows &&
            rows.Items.Any(item => item is EvidenceObject effect && effect.Get("zone") is EvidenceText { Value: "arts_strength" });

        internal void Include(EvidenceObject row, EvidenceValue at, bool window)
        {
            if (EffectIdentity.CompareKeys(global, at) <= 0) return;
            var target = Key(row.Get("target_character_key"));
            if (!window && Key(row.Get("target_enemy_key")) is { Length: > 0 } enemy) target = enemy;
            if (target.Length == 0)
            {
                global = Min(global, at);
                return;
            }
            void Mark(Dictionary<string, EvidenceValue> map, string key) =>
                map[key] = map.TryGetValue(key, out var saved) ? Min(saved, at) : at;
            Mark(targets, target);
            if (window)
            {
                if (Arts(row.Get("zone_effects")) || Arts(row.Get("dynamic_effects"))) Mark(arts, target);
                if (CatalogValues.Truth(row.Get("requires_enable_observation")))
                {
                    // Before the first known enable the entire hit may be flagged,
                    // even when this window belongs to a different party member.
                    if (row.Get("enable_observations") is EvidenceArray { Items.Count: > 0 } rows
                        && rows.Items[0] is EvidenceObject first && first.Get("operationSeq") is EvidenceInteger seq)
                        enable.Add((at, seq));
                    else global = Min(global, at);
                }
                return;
            }
            Mark(actors, Key(row.Get("target_actor_id")));
            Mark(instances, Key(row.Get("uid")));
        }

        // A status samples its provider's arts at application, including
        // applications in the old snapshot which disappeared in this revision.
        internal void IncludeStatusTargets(EvidenceObject[] windows)
        {
            if (arts.Count == 0) return;
            foreach (var row in windows)
            {
                if (!arts.TryGetValue(Key(row.Get("source_character_key")), out var changed)) continue;
                if (row.Get("start_ts_ms") is not EvidenceInteger start) { global = Min(global, changed); continue; }
                if (EffectIdentity.CompareKeys(start, changed) < 0) continue;
                var target = Key(row.Get("target_character_key"));
                targets[target] = targets.TryGetValue(target, out var prior) ? Min(prior, start) : start;
            }
        }

        internal bool Affects(EvidenceObject hit)
        {
            if (hit.Get("ts_ms") is not EvidenceInteger time || !CatalogValues.Truth(hit.Get("line_no"))
                || EffectIdentity.CompareKeys(time, global) >= 0) return true;
            foreach (var (start, seq) in enable)
                if (EffectIdentity.CompareKeys(time, start) >= 0 &&
                    (hit.Get("packet_seq_id") is not EvidenceInteger observed || observed.Value < seq.Value)) return true;
            bool Changed(Dictionary<string, EvidenceValue> map, string field) =>
                map.TryGetValue(Key(hit.Get(field)), out var start) && EffectIdentity.CompareKeys(time, start) >= 0;
            return Changed(targets, "character_key") || Changed(targets, "target_enemy_key")
                || Changed(actors, "target_actor_id") || Changed(instances, "event_inst_id");
        }
    }
}
