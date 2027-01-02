using System.Globalization;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Resources;

namespace EndfieldLogs.Core.Reporting;

// Resolve the allocating window, never the nearest cast or another application of the same effect.
internal sealed class SkillEffectOrigins
{
    private readonly Dictionary<int, EvidenceObject> lines = [];
    private readonly Dictionary<EvidenceObject, string> resolved = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(int Session, string Actor, string Uid), EvidenceObject> instances = [];
    private readonly Dictionary<(int Session, string Actor, string Effect, string Uid), string> damagingBuffs = [];
    private readonly List<int> sessionStarts = [];
    private readonly SkillResourceCatalog? catalog;

    private static string Text(EvidenceObject row, string key) => row.Get(key) switch
    {
        EvidenceText s => s.Value,
        EvidenceInteger i => i.Value.ToString(CultureInfo.InvariantCulture),
        _ => ""
    };

    internal SkillEffectOrigins(IReadOnlyList<EvidenceObject> records, SkillResourceCatalog? catalog,
        IReadOnlyList<ResourceStamp>? stamps = null)
    {
        this.catalog = catalog;
        // UID namespaces restart on reconnect. Parent buffs may not themselves be clocked.
        if (stamps != null)
            for (int i = 1; i < stamps.Count; i++)
                if (stamps[i].Session != stamps[i - 1].Session) sessionStarts.Add(stamps[i].Line);
        foreach (var row in records)
        {
            if (row.Get("line_no") is EvidenceInteger line && line.Value > 0 && line.Value <= int.MaxValue)
                lines.TryAdd((int)line.Value, row);
            if (Text(row, "uid") is { Length: > 0 } uid && uid is not ("0" or "4294967295"))
                instances.TryAdd((Session(row), Text(row, "source_character_key"), uid), row);
        }
    }

    private int Session(EvidenceObject row)
    {
        if (sessionStarts.Count == 0 || row.Get("line_no") is not EvidenceInteger line) return 0;
        int index = sessionStarts.BinarySearch((int)line.Value);
        return index < 0 ? ~index : index + 1;
    }

    // Only full reports need these labels. Never promote an inferred source to a gameplay condition.
    internal void BindHits(ReportHitInput[] hits)
    {
        for (int i = 0; i < hits.Length; i++)
        {
            var hit = hits[i].Evidence;
            var effect = Text(hit, "skill_key");
            if (!effect.StartsWith("buff_", StringComparison.Ordinal)) continue;
            var actor = Text(hit, "character_key");
            var skill = Template(hit, "original_template_int_id", actor);
            string uid = Text(hit, "event_inst_id");
            if (skill.Length == 0 && instances.TryGetValue((Session(hit), actor, uid), out var source)
                && Text(source, "event_key") == effect)
                skill = Resolve(source);
            if (skill.Length == 0) continue;
            var fields = new Dictionary<string, EvidenceValue>(hit.Fields) { ["_origin_skill"] = new EvidenceText(skill) };
            hits[i] = hits[i] with { Evidence = new(fields) };
            if (uid is "" or "0" or "4294967295") continue;
            var key = (Session(hit), actor, effect, uid);
            if (!damagingBuffs.TryAdd(key, skill) && damagingBuffs[key] != skill) damagingBuffs[key] = "";
        }
    }

    private string Template(EvidenceObject row, string field, string actor)
    {
        var id = Text(row, field);
        if (id.Length == 0 || catalog?.Skills.GetValueOrDefault(id) is not { } skill) return "";
        return SkillIdentityCatalog.CharacterFamilyMatches(actor, ActorIdentity.CharacterKey(skill)) ? skill : "";
    }

    internal IReadOnlyList<EvidenceObject> Bind(IReadOnlyList<EvidenceObject> rows, bool windows)
    {
        EvidenceObject[]? result = null;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (!windows && !ResourceRules.Tracked(Text(row, "event_key"))) continue;
            if (row.Get(windows ? "start_line_no" : "line_no") is not EvidenceInteger number ||
                number.Value <= 0 || number.Value > int.MaxValue) continue;
            var record = windows ? lines.GetValueOrDefault((int)number.Value) : row;
            if (record == null || Text(record, "source_character_key") != Text(row, "source_character_key")) continue;
            if (!resolved.TryGetValue(record, out var skill)) resolved[record] = skill = Resolve(record);
            if (skill.Length == 0 && !row.Fields.ContainsKey("_grant_origin")) continue;
            result ??= rows.ToArray();
            var fields = new Dictionary<string, EvidenceValue>(row.Fields);
            fields.Remove("_grant_origin");
            if (skill.Length > 0) fields["_origin_skill"] = new EvidenceText(skill);
            result[i] = new(fields);
        }
        return result ?? rows;
    }

    internal string Resolve(EvidenceObject current)
    {
        var provider = Text(current, "source_character_key");
        if (provider.Length == 0) return "";
        var session = Session(current);
        HashSet<string>? visited = null;
        while (Text(current, "source_character_key") == provider)
        {
            if (Text(current, "source_skill_key") is { Length: > 0 } named) return named;
            if (damagingBuffs.TryGetValue((session, provider, Text(current, "event_key"), Text(current, "uid")), out var hitSkill)
                && hitSkill.Length > 0) return hitSkill;
            IEnumerable<EvidenceObject> observations = current.Get("_grant_origin") is EvidenceObject grant ? [grant]
                : current.Get("origin_observations") is EvidenceArray origins ? origins.Items.OfType<EvidenceObject>() : [];
            string? parent = null, skill = null;
            foreach (var origin in observations)
            {
                if (Text(origin, "environmentType") == "Skill")
                {
                    string key = Text(origin, "templateStrId");
                    if (key.Length == 0) key = Template(origin, "templateIntId", provider);
                    if (key.Length == 0 || !SkillIdentityCatalog.CharacterFamilyMatches(provider, ActorIdentity.CharacterKey(key))) continue;
                    if (skill != null && skill != key) return "";
                    skill = key;
                }
                else if (Text(origin, "environmentType") == "Buff")
                {
                    var uid = Text(origin, "environmentInstId");
                    if (parent != null && parent != uid) return "";
                    parent = uid;
                }
            }
            if (skill != null) return skill;
            if (parent == null || !(visited ??= []).Add(parent) || !instances.TryGetValue((session, provider, parent), out var next)) break;
            current = next;
        }
        return "";
    }
}
