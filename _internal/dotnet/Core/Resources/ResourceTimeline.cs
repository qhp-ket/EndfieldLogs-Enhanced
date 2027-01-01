using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Reporting;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

/// <summary>Ordered resource observations for one battle, independent of damage projections.</summary>
internal sealed class ResourceTimeline(ResourceClock clock)
{
    // The old stable sort put signals before records at the same operation, then
    // each record's start before its detach. Keep the tie breakers across batches.
    internal readonly record struct Step(int Order, double Line, EvidenceObject Row, bool End, bool Record, int Index);
    private static readonly IComparer<Step> Order = Comparer<Step>.Create((a, b) =>
        (a.Order, a.Record, a.Index, a.End).CompareTo((b.Order, b.Record, b.Index, b.End)));
    private List<Step> steps = [];
    private IReadOnlyList<EvidenceObject> previousRecords = [], previousSignals = [];
    internal ResourceClock Clock => clock;
    internal ResourceInstances Instances { get; private set; } = new([]);
    internal Step this[int index] => steps[index];
    internal int Count => steps.Count;
    private Dictionary<int, string>? effectSkills;
    internal string EffectSkill(int line)
    {
        if (effectSkills == null)
        {
            effectSkills = [];
            foreach (var record in previousRecords)
                if (Origin.SkillOf(record) is { Length: > 0 } skill)
                    effectSkills[(int)Number(record, "line_no")] = skill;
        }
        return effectSkills.GetValueOrDefault(line) ?? "";
    }
    internal int LastReference { get; private set; }
    internal int Common { get; private set; }

    private object? recordToken;
    private IReadOnlyList<EvidenceObject> Relevant(IReadOnlyList<EvidenceObject> records, out bool stable)
    {
        var live = records as LiveRows<EvidenceObject>;
        stable = live != null && live.Follows(recordToken) && live.Changed.Count == 0;
        recordToken = live?.Token;
        if (!stable) return records.Where(row => Tracked(Text(row, "event_key"))).ToArray();
        List<EvidenceObject>? next = null;
        for (var i = live!.AppendedAt; i < live.Count; i++)
            if (Tracked(Text(live[i], "event_key"))) (next ??= new(previousRecords)).Add(live[i]);
        return next ?? previousRecords;
    }

    internal void Update(IReadOnlyList<EvidenceObject> records, IReadOnlyList<EvidenceObject> signals)
    {
        effectSkills = null;
        // Drop unrelated effects before checking the prefix. Damage evidence is
        // already validated separately by the ordinary allocation frontier.
        records = Relevant(records, out var stable);
        // A late snapshot can close an instance opened in a much earlier batch.
        // Rebuild aliases in that case, even when the update was appended in order.
        var append = Prefix(previousSignals, signals) && (stable || Prefix(previousRecords, records));
        if (append)
            for (var i = previousRecords.Count; i < records.Count; i++)
                if (records[i].Get("snapshot_update") is EvidenceBoolean { Value: true }) { append = false; break; }

        var old = steps;
        var bindings = Instances;
        var start = append ? steps.Count : 0;
        if (!append)
        {
            Instances = new(records);
            steps = [];
            LastReference = 0;
        }
        for (var i = append ? previousSignals.Count : 0; i < signals.Count; i++)
            Add(Number(signals[i], "line_no"), signals[i], false, false, i);
        for (var i = append ? previousRecords.Count : 0; i < records.Count; i++)
        {
            var record = records[i];
            var key = Text(record, "event_key");
            var line = Number(record, "line_no");
            if (record.Get("snapshot_update") is EvidenceBoolean { Value: true } ||
                line <= 0 || Text(record, "target_actor_id") is "" or "0") continue;
            var row = Instances.First(record, clock);
            Add(line, row, false, true, i);
            var end = Number(row, "end_line_no");
            LastReference = Math.Max(LastReference, (int)Math.Max(end, Number(row, "snapshot_end_line_no")));
            if (clock.Order(end) > clock.Order(line) &&
                (Attachment(key) != null || key is MoltenFlame.Energy or Typhoeus.Energy or Typhoeus.Ammo) &&
                row.Get("end_is_observation_boundary") is not EvidenceBoolean { Value: true })
                Add(end, row, true, true, i);
        }
        if (steps.Count - start > 1)
            steps.Sort(start, steps.Count - start, Order);
        Common = start;
        if (!append)
        {
            // A split observation may point at a different original cast even
            // when the first and last observations have the same boundaries.
            var comparable = Instances.SameBindings(bindings) ? Math.Min(old.Count, steps.Count) : 0;
            while (Common < comparable)
            {
                var a = old[Common];
                var b = steps[Common];
                if (a.Line != b.Line || a.End != b.End || a.Record != b.Record || !SameObservation(a.Row, b.Row)) break;
                Common++;
            }
        }
        else if (start > 0 && start < steps.Count && Order.Compare(steps[start - 1], steps[start]) > 0)
        {
            var first = steps[start];
            while (Common > 0 && Order.Compare(steps[Common - 1], first) > 0) Common--;
            steps.Sort(Common, steps.Count - Common, Order);
        }
        effectSkills = null;
        previousRecords = records;
        previousSignals = signals;
    }

    private void Add(double line, EvidenceObject row, bool end, bool record, int index)
    {
        steps.Add(new(clock.Order(line), line, row, end, record, index));
        LastReference = Math.Max(LastReference, (int)line);
    }

    // The discovery watermark and hit-binding diagnostics change continuously,
    // even when no layer, boundary or game action has changed. Neither is read by
    // the resource rules. Compare all other fields, including exact scalar types.
    private static bool SameObservation(EvidenceObject a, EvidenceObject b)
    {
        if (ReferenceEquals(a, b)) return true;
        var remaining = b.Fields.Count - (b.Fields.ContainsKey("packet_modifier_last_seen_ts_ms") ? 1 : 0)
            - (b.Fields.ContainsKey("dynamic_bb_events") ? 1 : 0);
        foreach (var (key, value) in a.Fields)
        {
            if (key is "packet_modifier_last_seen_ts_ms" or "dynamic_bb_events") continue;
            if (!b.Fields.TryGetValue(key, out var other) || !EffectRecordCache.Same(value, other)) return false;
            remaining--;
        }
        return remaining == 0;
    }

    private static bool Prefix(IReadOnlyList<EvidenceObject> before, IReadOnlyList<EvidenceObject> next)
    {
        if (AppendBuffer<EvidenceObject>.Continues(before, next)) return true;
        if (before.Count > next.Count) return false;
        for (int i = 0; i < before.Count; i++)
            if (!SameObservation(before[i], next[i])) return false;
        return true;
    }
}
