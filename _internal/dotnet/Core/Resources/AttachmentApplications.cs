using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Tracing;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Named placeholder grants are individual operations, not persistent BUFF instances.
internal sealed class AttachmentApplications
{
    internal static EvidenceObject? NativeGrant(int line, TraceEvent item, IReadOnlyDictionary<string, string>? squad)
    {
        var data = item.Data;
        // A new lifecycle row already supplies the same grant, including its end evidence.
        if (data.Get("buff_seq") is EvidenceInteger || !BuffApplication.NamedPlaceholder(data)) return null;
        var key = Text(data, "template");
        var target = Text(data, "target_id");
        var source = Text(data, "source_actor_id");
        var owner = squad?.GetValueOrDefault(source) ?? ActorIdentity.CharacterKey(Text(data, "source")) ?? "";
        return Grant(line, item.CapturedAtMs, key, target, owner);
    }

    // Only v1/v2 need to pair separately recorded lifecycle and creation rows.
    private readonly record struct Application(string Session, long Sequence, string Target, string Source, string Template);
    private readonly Dictionary<Application, int> starts = [];
    private long timestamp;

    internal EvidenceObject? MissingStart(int line, TraceEvent item, IReadOnlyDictionary<string, string>? squad)
    {
        var start = item.Type == "buff_start";
        var row = start ? item.Data : item.Data.Get("observation") as EvidenceObject;
        if (row == null || Text(row, "buff_inst_id") != "4294967295") return null;
        var key = Text(row, "template");
        if (Attachment(key) == null) return null;
        var target = Text(row, "target_id");
        var source = Text(row, "source_actor_id");
        var session = Text(item.Source, "session_id");
        if (target is "" or "0" || session == "" ||
            item.Source.Get("operation_seq") is not EvidenceInteger seq || seq.Value.Sign < 0 || seq.Value > long.MaxValue)
            return null;

        if (timestamp != item.CapturedAtMs)
        {
            starts.Clear();
            timestamp = item.CapturedAtMs;
        }
        var application = new Application(session, (long)seq.Value, target, source, key);
        if (start)
        {
            starts[application] = starts.GetValueOrDefault(application) + 1;
            return null;
        }
        if (starts.Remove(application, out var matches))
        {
            if (matches > 1) starts[application] = matches - 1;
            return null;
        }

        // A placeholder can inherit a previous template. Require an explicitly
        // identified grant, not just a snapshot or an update to its blackboard.
        if (Text(row, "source_event") is not ("BattleOpAddBuff" or "BattleOpTriggerAction") ||
            Text(row, "observation_kind") != "creation_or_refresh" ||
            Number(row, "buff_num_id") <= 0 && Text(row, "buff_id") != key) return null;
        var owner = squad?.GetValueOrDefault(source) ?? "";
        return Grant(line, timestamp, key, target, owner);
    }

    private static EvidenceObject Grant(int line, long timestamp, string key, string target, string owner) =>
        BuffEvidence.Object(("event_key", new EvidenceText(key)), ("line_no", new EvidenceInteger(line)),
            ("ts_ms", new EvidenceInteger(timestamp)), ("target_actor_id", new EvidenceText(target)),
            ("source_character_key", new EvidenceText(owner)));
}
