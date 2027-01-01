using EndfieldLogs.Runtime.Events;
using System.Numerics;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Models;
using static EndfieldLogs.Runtime.Tracing.TraceData;
using Row = (long Serial, EndfieldLogs.Core.Models.BattleLogEvent Event);

namespace EndfieldLogs.Runtime.Tracing;

internal sealed partial class RecordingContext
{
    private readonly AttachmentInstances attachments = new();
    private readonly Dictionary<BigInteger, ActiveBuff> buffs = [];

    private sealed class ActiveBuff
    {
        internal Row? Add, Create, Enable, Keyword;
        private Row? reduction;
        private readonly List<Row> grants = [];
        internal IEnumerable<Row> Events => new[] { Add, Create, Enable, Keyword, reduction }
            .OfType<Row>().Concat(grants);

        internal void Grant(Row row)
        {
            grants.Add(row);
            // After four newer applications the entire pre-reduction group was displaced.
            if (reduction is { } before && grants.Count >= AttachmentTemplate.Capacity &&
                grants[^AttachmentTemplate.Capacity].Serial > before.Serial) reduction = null;
            if (reduction == null && grants.Count > AttachmentTemplate.Capacity) grants.RemoveAt(0);
        }

        internal void Reduce(Row row, int countBefore)
        {
            // Replaying the anchor plus the last (countBefore - 1) grants and
            // this reduction leaves exactly the surviving FIFO contributors.
            if (grants.Count >= countBefore) grants.RemoveRange(0, grants.Count - countBefore + 1);
            reduction = row;
        }
    }

    private void ObserveBuff(BattleLogEvent value, EvidenceObject row)
    {
        if (value.EventType == "BattleOpSetBuffEnableState")
        {
            foreach (var (key, state) in Obj(row.Get("states")).Fields)
                if (BigInteger.TryParse(key, out var uid) && buffs.TryGetValue(uid, out var active))
                    active.Enable = (++serial, With(value, "states", Make((key, state))));
            return;
        }
        if (value.EventType == "BattleOpTriggerAction")
        {
            var action = Obj(row.Get("action"));
            foreach (var field in new[] { "create_buff_action", "finish_buff_action", "remove_buff_action" })
            {
                if (action.Get(field) is not EvidenceObject body) continue;
                var key = field == "finish_buff_action" ? "finish_buffs" : "details";
                if (body.Get(key) is not EvidenceArray details) continue;
                var create = field == "create_buff_action";
                var phase = Int(row.Get("trigger_type"));
                if (create && phase != 0 && phase != 2) continue;
                for (var i = 0; i < details.Items.Count; i++)
                {
                    if (details.Items[i] is not EvidenceObject detail) continue;
                    if (TraceData.Id(detail.Get("buff_inst_id")) is not { } uid) continue;
                    // Select only the active detail; a sibling damage action cannot seed history.
                    var subset = new Dictionary<string, EvidenceValue> { [key] = new EvidenceArray([detail]) };
                    if (body.Fields.TryGetValue("finish_layer_cnt", out var count)) subset["finish_layer_cnt"] = count;
                    var parts = new Dictionary<string, EvidenceValue> { [field] = new EvidenceObject(subset) };
                    foreach (var name in new[] { "action_type", "action_id" })
                        if (action.Fields.TryGetValue(name, out var part)) parts[name] = part;
                    var seed = With(With(value, "action", new EvidenceObject(parts)), "context_detail_index", new EvidenceInteger(i));
                    if (create && phase == 0) Start(seed, uid, detail, true);
                    else Finish(seed, uid, row, detail);
                }
            }
            return;
        }
        if (TraceData.Id(row.Get("buff_inst_id")) is not { } instance) return;
        if (value.EventType == "BattleOpAddBuff") Start(value, instance, row, false);
        else if (value.EventType == "BattleOpFinishBuff") Finish(value, instance, row, null);
        else if (value.EventType == "BattleOpTriggerKeyword" && buffs.TryGetValue(instance, out var active))
            active.Keyword = (++serial, value);
    }

    private void Start(BattleLogEvent value, BigInteger uid, EvidenceObject row, bool create)
    {
        var code = trace.ResolveBuff(row.Get(create ? "buff_id" : "str_id"), row.Get(create ? "buff_num_id" : "int_id"));
        var target = TraceData.Id(row.Get(create ? "target_id" : "target_inst_id"));
        if (uid != uint.MaxValue && target != null && attachments.Bound(target.Value, code) is { } old && old != uid)
            buffs.Remove(old);
        var group = attachments.Apply(uid, target, code);
        if (uid == uint.MaxValue)
        {
            if (group != null && buffs.TryGetValue(group.Uid, out var owner)) owner.Grant((++serial, value));
            return;
        }
        if (!buffs.TryGetValue(uid, out var active)) buffs[uid] = active = new();
        if (create) active.Create = (++serial, value);
        else active.Add = (++serial, value);
    }

    private void Finish(BattleLogEvent value, BigInteger uid, EvidenceObject row, EvidenceObject? detail)
    {
        if (attachments.Finish(uid, row, detail) is { } group && buffs.TryGetValue(uid, out var entry))
            entry.Reduce((++serial, value), group.Count + (int)AttachmentInstances.Reduction(row)!.Value);
        else buffs.Remove(uid);
    }
}
