using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

/// <summary>固定 Python 样本只有普通贡献。先检查新增分区，再对照所有原始字段。</summary>
internal static class OrdinarySnapshotContract
{
    internal static EvidenceObject? Comparable(EvidenceObject? snapshot)
    {
        if (snapshot == null) return null;
        var copy = (EvidenceObject)EvidenceJson.Clone(snapshot);
        static IEnumerable<EvidenceObject> Rows(EvidenceObject parent, string key) =>
            parent.Get(key) is EvidenceArray array ? array.Items.OfType<EvidenceObject>() : [];
        static void Verify(EvidenceObject row, double total, bool? isAttacker)
        {
            if (isAttacker == null && total == 0 && !row.Fields.ContainsKey("rdmg_sources")) return;
            if (BattleEvidence.Sources(row) is not { Resource: null } parts ||
                row.Get("rdmg_sources") is not EvidenceObject fields || fields.Fields.Count != 2 ||
                (isAttacker == true && parts.Support != 0) || (isAttacker == false && parts.Attacker != 0) ||
                Math.Abs(parts.Attacker + parts.Support - total) > (isAttacker == null ? 1e-7 : .0000501))
                throw new InvalidDataException("普通贡献来源与逐击身份或 rDMG 合计不一致");
            ((Dictionary<string, EvidenceValue>)row.Fields).Remove("rdmg_sources");
        }
        foreach (var row in Rows(copy, "participants"))
            Verify(row, BattleEvidence.Number(row.Get("total_rd")) ?? 0, null);
        foreach (var hit in Rows(copy, "timeline_events"))
            foreach (var share in Rows(hit, "rdps_contributions"))
                Verify(share, BattleEvidence.Number(share.Get("value")) ?? 0,
                    Equals(hit.Get("source_character_key"), share.Get("character_key")));
        return copy;
    }
}
