using EndfieldLogs.Core.Events;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Named placeholder grants are individual operations, not persistent BUFF instances.
internal sealed class AttachmentApplications
{
    // Permanent resource counters also use the shared UID on subsequent grants.
    // Only the listed counters represent independent stock changes.
    private static bool GrantsLayer(string key) => Attachment(key) != null ||
        key is MoltenFlame.Energy or Typhoeus.Energy or Typhoeus.Ammo;

    internal static EvidenceObject? NativeGrant(int line, BattleEvent item, IReadOnlyDictionary<string, string>? squad)
    {
        var data = item.Data;
        // A new lifecycle row already supplies the same grant, including its end evidence.
        var applied = item.Grant;
        if (applied.StartsInstance || !BuffApplication.ExplicitPlaceholder(data)) return null;
        var key = applied.Template ?? "";
        if (!GrantsLayer(key)) return null;
        var target = applied.Target ?? "";
        var source = applied.Actor ?? "";
        var owner = squad?.GetValueOrDefault(source) ?? ActorIdentity.CharacterKey(Text(data, "source")) ?? "";
        var grant = Grant(line, item.CapturedAtMs, key, target, owner);
        if (BuffApplication.GrantOrigin(data) is { } origin)
            ((Dictionary<string, EvidenceValue>)grant.Fields)["_grant_origin"] = origin;
        return grant;
    }

    // Only v1/v2 need to pair separately recorded lifecycle and creation rows.
    private readonly record struct Application(string Target, string Source, string Template);
    private readonly Dictionary<Application, int> starts = [];
    private (string Session, long Operation) current;

    internal EvidenceObject? MissingStart(int line, BattleEvent item, IReadOnlyDictionary<string, string>? squad)
    {
        var start = item.Type == "buff_start";
        var row = start ? item.Data : item.Data.Get("observation") as EvidenceObject;
        if (row == null || Text(row, "buff_inst_id") != "4294967295") return null;
        var key = Text(row, "template");
        if (!GrantsLayer(key)) return null;
        var target = Text(row, "target_id");
        var source = Text(row, "source_actor_id");
        var session = Text(item.Source, "session_id");
        if (target is "" or "0" || session == "" ||
            item.Source.Get("operation_seq") is not EvidenceInteger seq || seq.Value.Sign < 0 || seq.Value > long.MaxValue)
            return null;

        if (current != (session, (long)seq.Value))
        {
            starts.Clear();
            current = (session, (long)seq.Value);
        }
        var application = new Application(target, source, key);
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
        return Grant(line, item.CapturedAtMs, key, target, owner);
    }

    private static EvidenceObject Grant(int line, long timestamp, string key, string target, string owner) =>
        BuffEvidence.Object(("event_key", new EvidenceText(key)), ("line_no", new EvidenceInteger(line)),
            ("ts_ms", new EvidenceInteger(timestamp)), ("target_actor_id", new EvidenceText(target)),
            ("source_character_key", new EvidenceText(owner)));
}
