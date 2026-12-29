using System.Numerics;
using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

// The private cache supplements timeline rows with facts that the display projection would otherwise lose.
// Full-precision ordinary credits, attackers and targets already live on the timeline. Never store a second ledger.
internal static class HistoryResourceEvidence
{
    private static readonly string[] HitFields = ["line_no", "ts_ms", "skill_key", "skill_level", "action_id",
        "damage_unit_index", "event_inst_id", "event_owner_id", "dynamic_bb_values", "calc_bb_values",
        "_resource_damage_factor", "_resource_effects"];
    private static readonly string[] RecordFields = ["line_no", "ts_ms", "uid", "event_key", "raw_event_key",
        "target_actor_id", "source_character_key", "source_skill_key", "skill_inst_id", "bb_values", "end_line_no",
        "end_ts_ms", "end_is_observation_boundary", "snapshot_end_ts_ms", "snapshot_end_line_no"];
    private static readonly IReadOnlyDictionary<BigInteger, EvidenceValue> Empty = new Dictionary<BigInteger, EvidenceValue>();

    private static Dictionary<string, EvidenceValue> Select(EvidenceObject row, string[] fields)
    {
        Dictionary<string, EvidenceValue> selected = new(StringComparer.Ordinal);
        foreach (var field in fields)
            if (row.Get(field) is not (EvidenceNull or EvidenceObject { Fields.Count: 0 } or EvidenceArray { Items.Count: 0 }))
                selected.Add(field, row.Get(field));
        return selected;
    }

    internal static EvidenceObject Capture(EvidenceObject report, ResourceEvidence evidence)
    {
        var hits = new EvidenceValue[evidence.Ordinary.Hits.Count];
        var events = ((EvidenceArray)report.Get("timeline_events")).Items;
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i] is not EvidenceObject item || item.Get("_credit_index") is not EvidenceInteger ordinal) continue;
            ((Dictionary<string, EvidenceValue>)item.Fields).Remove("_credit_index");
            var index = (int)ordinal.Value;
            var facts = Select(evidence.Ordinary.Hits[index].Evidence, HitFields);
            facts["row"] = new EvidenceInteger(i);
            hits[index] = new EvidenceObject(facts);
        }
        if (hits.Any(row => row is null)) throw new InvalidDataException("伤害事件索引不完整");
        var records = evidence.Records.Where(row => Tracked(Text(row, "event_key")))
            .Select(row => (EvidenceValue)new EvidenceObject(Select(row, RecordFields))).ToArray();
        return BuffEvidence.Object(("hits", new EvidenceArray(hits)), ("records", new EvidenceArray(records)),
            ("signals", new EvidenceArray(evidence.Signals)));
    }

    internal static (ResourceEvidence Evidence, int[] Rows) Read(EvidenceObject report, EvidenceObject input, CancellationToken token)
    {
        if (input.Get("hits") is not EvidenceArray stored || report.Get("timeline_events") is not EvidenceArray events ||
            input.Get("records") is not EvidenceArray records || input.Get("signals") is not EvidenceArray signals ||
            report.Get("participants") is not EvidenceArray participants)
            throw new InvalidDataException("缺少附着贡献计算证据");
        var rows = new int[stored.Items.Count];
        var hits = new ReportHitInput[rows.Length];
        for (var i = 0; i < hits.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (stored.Items[i] is not EvidenceObject facts || facts.Get("row") is not EvidenceInteger ordinal ||
                ordinal.Value < 0 || ordinal.Value >= events.Items.Count || events.Items[(int)ordinal.Value] is not EvidenceObject row ||
                row.Get("rdps_contributions") is not EvidenceArray credits)
                throw new InvalidDataException("附着贡献的逐击索引无效");
            rows[i] = (int)ordinal.Value;
            Dictionary<string, EvidenceValue> amounts = new(StringComparer.Ordinal);
            foreach (var credit in credits.Items.OfType<EvidenceObject>())
            {
                if (credit.Get("rdmg_sources") is not EvidenceObject sources) throw new InvalidDataException("缺少普通分配来源");
                amounts[Text(credit, "character_key")] = new EvidenceReal(Number(sources, "attacker") + Number(sources, "support"));
            }
            var fields = new Dictionary<string, EvidenceValue>(facts.Fields)
            {
                ["character_key"] = row.Get("source_character_key"), ["target_actor_id"] = row.Get("target_actor_id"),
                ["rdps_contributions"] = new EvidenceObject(amounts),
            };
            hits[i] = new(new(fields), Empty, Empty, Empty);
        }
        var totals = participants.Items.OfType<EvidenceObject>().ToDictionary(
            row => Text(row, "character_key"), row => Number(row, "total_rd"), StringComparer.Ordinal);
        DamageShareResult ordinary = new(hits, [], totals, BuffEvidence.Object());
        return (new(ordinary, new(hits, false), records.Items.OfType<EvidenceObject>().ToArray(),
            signals.Items.OfType<EvidenceObject>().ToArray()), rows);
    }
}
