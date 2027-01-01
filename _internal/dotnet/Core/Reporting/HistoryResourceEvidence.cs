using System.Numerics;
using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

// The private cache supplements timeline rows with facts that the display projection would otherwise lose.
// Full-precision ordinary credits, attackers and targets already live on the timeline. Never store a second ledger.
internal static class HistoryResourceEvidence
{
    private static readonly string[] HitFields = ["line_no", "ts_ms", "skill_key", "skill_level", "action_id",
        "damage_unit_index", "event_inst_id", "event_owner_id", "dynamic_bb_values", "calc_bb_values",
        "_resource_damage_factor", "_resource_attack_basis", "_resource_effects", "_arts_support", "_nested_items", "_gain_plan", "_skill_gains"];
    private static readonly string[] RecordFields = ["line_no", "ts_ms", "uid", "event_key", "raw_event_key",
        "target_actor_id", "source_character_key", "source_skill_key", "_origin_skill", "skill_inst_id", "bb_values", "end_line_no",
        "end_ts_ms", "end_is_observation_boundary", "snapshot_update", "raw_duration_ms", "snapshot_end_ts_ms", "snapshot_end_line_no"];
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
            // Only nested arts change the original support terms before the ordinary credit is exported.
            if (item.Get("status_arts") is not EvidenceArray) facts.Remove("_skill_gains");
            facts["row"] = new EvidenceInteger(i);
            hits[index] = new EvidenceObject(facts);
        }
        if (hits.Any(row => row is null)) throw new InvalidDataException("伤害事件索引不完整");
        var records = evidence.Records.Where(row => Tracked(Text(row, "event_key")))
            .Select(row => (EvidenceValue)new EvidenceObject(Select(row, RecordFields))).ToArray();
        var stamps = (evidence.Stamps ?? []).Select(s => (EvidenceValue)new EvidenceArray([
            new EvidenceInteger(s.Line), new EvidenceInteger(s.Session), new EvidenceInteger(s.Operation), new EvidenceInteger(s.Tick)
        ])).ToArray();
        return BuffEvidence.Object(("hits", new EvidenceArray(hits)), ("records", new EvidenceArray(records)),
            ("signals", new EvidenceArray(evidence.Signals)), ("resource_clock", new EvidenceArray(stamps)));
    }

    private static ResourceStamp[] ReadClock(EvidenceObject input)
    {
        if (input.Get("resource_clock") is EvidenceNull) return [];
        if (input.Get("resource_clock") is not EvidenceArray clock) throw new InvalidDataException("资源时钟无效");
        var stamps = new ResourceStamp[clock.Items.Count];
        for (var i = 0; i < stamps.Length; i++)
        {
            if (clock.Items[i] is not EvidenceArray { Items: [EvidenceInteger line, EvidenceInteger session,
                    EvidenceInteger operation, EvidenceInteger tick] } ||
                line.Value <= (i > 0 ? stamps[i-1].Line : 0) || line.Value > int.MaxValue ||
                session.Value < 0 || session.Value > int.MaxValue || operation.Value < -1 || operation.Value > long.MaxValue ||
                tick.Value < -1 || tick.Value > long.MaxValue)
                throw new InvalidDataException("资源事件的时钟记录无效");
            stamps[i] = new((int)line.Value, (int)session.Value, (long)operation.Value, (long)tick.Value);
        }
        return stamps;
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
            Dictionary<string, EvidenceValue>? items = null, gains = null;
            foreach (var credit in credits.Items.OfType<EvidenceObject>())
            {
                if (credit.Get("rdmg_sources") is not EvidenceObject sources) throw new InvalidDataException("缺少普通分配来源");
                var owner = Text(credit, "character_key");
                if (row.Get("status_arts") is not EvidenceArray && credit.Get("support_terms") is EvidenceObject terms)
                    (gains ??= [])[owner] = terms;
                if (sources.Get("items") is EvidenceObject item) (items ??= [])[owner] = item;
                amounts[owner] = new EvidenceReal(Number(sources, "attacker") + Number(sources, "support"));
            }
            var fields = new Dictionary<string, EvidenceValue>(facts.Fields)
            {
                ["character_key"] = row.Get("source_character_key"), ["target_actor_id"] = row.Get("target_actor_id"),
                ["rdps_contributions"] = new EvidenceObject(amounts),
            };
            if (row.Get("source_skill_key") is EvidenceText skill) fields["_origin_skill"] = skill;
            if (gains != null) fields["_skill_gains"] = new EvidenceObject(gains);
            if (items != null) fields["_items"] = new EvidenceObject(items);
            if (row.Get("status_arts") is EvidenceArray arts) fields["status_arts"] = arts;
            hits[i] = new(new(fields), Empty, Empty, Empty);
        }
        var totals = participants.Items.OfType<EvidenceObject>().ToDictionary(
            row => Text(row, "character_key"), row => Number(row, "total_rd"), StringComparer.Ordinal);
        DamageShareResult ordinary = new(hits, [], totals, BuffEvidence.Object());
        return (new(ordinary, new(hits, false), records.Items.OfType<EvidenceObject>().ToArray(),
            signals.Items.OfType<EvidenceObject>().ToArray(), ReadClock(input)), rows);
    }
}
