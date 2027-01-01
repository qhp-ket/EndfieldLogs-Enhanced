using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Models;

namespace EndfieldLogs.Runtime.Tracing;

/// <summary>Observed mappings and live BUFF instances, without retained damage history.</summary>
internal sealed partial class RecordingContext(TraceRecording trace)
{
    private readonly Dictionary<string, (long Serial, BattleLogEvent Event)> rows = new(StringComparer.Ordinal);
    private long serial;
    public void Clear() { rows.Clear(); buffs.Clear(); attachments.Clear(); serial = 0; }
    private void Put(string key, BattleLogEvent value) => rows[key] = (++serial, value);
    private static string Id(EvidenceObject value, string key) => TraceData.Present(value.Get(key), "");
    private static BattleLogEvent With(BattleLogEvent value, string key, EvidenceValue data)
    {
        var payload = new Dictionary<string, object?>(value.Payload) { [key] = data };
        return value with { Payload = payload };
    }
    public void Observe(BattleLogEvent value, EvidenceObject? decoded = null)
    {
        var type = value.EventType;
        if (type is not ("SC_SELF_SCENE_INFO" or "LOADOUT" or "DUNGEON_CONTEXT" or "CONTRACT_TAGS" or "SC_SELF_SCENE_INFO_SKILLS"
            or "SC_OBJECT_ENTER_VIEW" or "SC_SYNC_ATTR" or "BattleOpSkillAttach" or "BattleOpSkillDetach" or "BattleOpAddBuff"
            or "BattleOpFinishBuff" or "BattleOpSetBuffEnableState" or "BattleOpTriggerKeyword" or "BattleOpTriggerAction")) return;
        if (type == "BattleOpTriggerAction" && value.Payload.GetValueOrDefault("action") is IReadOnlyDictionary<string, object?> actionPayload
            && !actionPayload.ContainsKey("create_buff_action") && !actionPayload.ContainsKey("remove_buff_action")
            && !actionPayload.ContainsKey("finish_buff_action")) return;
        var row = decoded ?? TraceData.Obj(TraceData.Value(value.Payload));
        if (type is "SC_SELF_SCENE_INFO" or "LOADOUT" or "DUNGEON_CONTEXT" or "CONTRACT_TAGS") Put(type, value);
        else if (type == "SC_SELF_SCENE_INFO_SKILLS") Put(type + "/" + Id(row, "owner_inst_id") + "/" + Id(row, "owner_templateid"), value);
        else if (type == "SC_OBJECT_ENTER_VIEW")
            foreach (var item in TraceData.Rows(row.Get("objects")))
                Put(type + "/" + Id(item, "battle_inst_id") + "/" + Id(item, "id"), With(value, "objects", new EvidenceArray([item])));
        else if (type == "SC_SYNC_ATTR")
            foreach (var item in TraceData.Rows(row.Get("attrs")))
                Put(type + "/" + Id(row, "battle_inst_id") + "/" + Id(row, "obj_id") + "/" + Id(item, "attr_type"), With(value, "attrs", new EvidenceArray([item])));
        else if (type == "BattleOpSkillAttach") Put(type + "/" + Id(row, "skill_inst_id"), value);
        else if (type == "BattleOpSkillDetach") rows.Remove("BattleOpSkillAttach/" + Id(row, "skill_inst_id"));
        else ObserveBuff(value, row);
    }
    public IReadOnlyList<BattleLogEvent> Snapshot() => rows.Values.Concat(buffs.Values.SelectMany(buff => buff.Events))
        .OrderBy(pair => pair.Serial).Select(pair => pair.Event).ToArray();
}
