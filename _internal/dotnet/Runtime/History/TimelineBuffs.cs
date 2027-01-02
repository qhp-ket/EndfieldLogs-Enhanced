using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;

namespace EndfieldLogs.Runtime.History;

public sealed record TimelineBuff(BuffEpisode Episode, string Label, string Description, TimelineBuffKind Kind,
    double? EnhancedUntil = null, string EnhancedSkill = "", string CastKey = "")
{
    public bool IsCombo => Episode.Key.Event == TimelineBuffs.Combo;
}

// Keep allocation windows unchanged. Per-hit modifiers describe individual hits,
// not the lifetime of a pending stack or the cast that consumes it.
public static partial class TimelineBuffs
{
    internal const string Combo = "buff_common_affixes_combo_trigger";
    private const string Consumed = "buff_common_affixes_skillimbue";
    private static string Text(EvidenceObject? row, string field) => row?.Get(field) switch
    {
        EvidenceText t => t.Value, EvidenceInteger i => i.Value.ToString(), _ => ""
    };
    private static IEnumerable<EvidenceObject> Rows(EvidenceValue value) =>
        value is EvidenceArray array ? array.Items.OfType<EvidenceObject>() : [];
    private static double Number(EvidenceObject row, string field) => BattleEvidence.Number(row.Get(field)) ?? 0;
    private static string Clean(string value) => value.Contains('_') || value.Contains("::") ? "" : value;
    private static string Join(params string[] values) =>
        string.Join(" · ", values.Where(value => value.Length > 0).Distinct());

    public static IEnumerable<TimelineBuff> Build(EvidenceObject snapshot, ResourceFiles? resources)
    {
        var records = Rows(snapshot.Get("buff_events")).ToArray();
        var lookup = records.ToLookup(r => Text(r, "uid"));
        var origin = ReportBuffEvents.DisplayOrigin(records, resources == null ? null : new SkillResourceCatalog(resources));
        var catalog = resources == null ? null : new ItemEffectCatalog(resources);
        var labels = BuffDisplay.Names(resources);
        var battle = snapshot.Get("battle") as EvidenceObject;
        double duration = battle == null ? 0 : Number(battle, "duration_ms");
        double scale = 1;
        if (Text(battle, "time_source") == "game_timer" && duration > 0 &&
            DateTimeOffset.TryParse(Text(battle, "battle_start_at"), out var first) &&
            DateTimeOffset.TryParse(Text(battle, "battle_end_at"), out var last) && last > first)
            scale = duration / (last - first).TotalMilliseconds;
        List<EvidenceObject> windows = [];
        Dictionary<string, ItemContributionLabels> equipment = [];
        foreach (var row in Rows(snapshot.Get("timeline_events")))
        {
            if (Text(row, "lane_type") != "buff") continue;
            var id = Text(row, "event_key");
            var split = id.IndexOf("::packet/", StringComparison.Ordinal);
            var effect = split < 0 ? id : id[..split];
            if (effect is Combo or Consumed or "buff_common_affixes_skillimbue_atk") continue;
            windows.Add(split < 0 ? row : new(new Dictionary<string, EvidenceValue>(row.Fields) { ["event_key"] = new EvidenceText(effect) }));
        }
        var casts = Rows(snapshot.Get("casts")).ToLookup(row => (Text(row, "character_key"), Number(row, "ts_ms_from_start")));
        var combos = ComboEpisodes(records, scale, duration);
        foreach (var episode in BuffDisplay.Build(windows).Concat(combos))
        {
            var row = episode.Evidence[0];
            var key = episode.Key;
            var id = key.Event;
            var owner = Clean(TimelineSkills.CharacterName(key.SourceCharacter, Text(row, "source_character_name")));
            if (key.SourceCharacter.Length == 0 && Text(row, "source_character_name").Length == 0) owner = "";
            if (id.StartsWith("buff_race_", StringComparison.Ordinal) && owner.Length == 0) owner = "关卡";
            var effect = id switch
            {
                Combo => "连击",
                "buff_race_character_normal_skill_dmg_up" => "战技增伤",
                "buff_common_poise_break_damage_taken_scale" => "失衡易伤",
                _ => Clean(Text(row, "buff_name")) is { Length: > 0 } recorded ? recorded :
                    labels.GetValueOrDefault(id) ?? SkillDisplayNames.Mechanism(id) ?? Clean(Text(row, "event_name"))
            };
            var known = Overlays.TimedBuffNames.Known(id);
            effect = known ?? Clean(effect);
            if (effect.Length == 0) effect = "状态效果";
            var item = id.StartsWith("buff_wpn_") ? ItemComponent.WeaponTrigger :
                id.StartsWith("buff_equipsuit_") ? ItemComponent.SuitTrigger : ItemComponent.None;
            string source;
            if (item != ItemComponent.None)
            {
                if (!equipment.TryGetValue(key.SourceCharacter, out var gear))
                    equipment[key.SourceCharacter] = gear = ItemContributionLabels.Find(snapshot, key.SourceCharacter);
                var zone = Rows(row.Get("effects")).Select(x => Text(x, "zone")).FirstOrDefault() ?? "";
                source = gear.Name(new(item, zone, id), catalog);
                var specific = ItemEffectLabels.Describe(new(item, zone, id), gear.Template);
                if (specific != "未细分" && known == null) effect = specific;
                // Keep the weapon/affix or set name. Append the normalized effect only once.
                var separator = source.LastIndexOf(" · ", StringComparison.Ordinal);
                if (separator >= 0) source = source[..separator];
            }
            else
            {
                var sources = episode.Evidence.Select(Resolve).Where(s => s.Length > 0).Distinct().ToArray();
                source = owner == "关卡" ? "" : string.Join("、", sources.Where(s =>
                    !sources.Any(other => other.StartsWith(s + " · ", StringComparison.Ordinal))));
            }
            string Resolve(EvidenceObject evidence)
            {
                if (SkillDisplayNames.ResistanceIgnore(id) is { } passive) return passive.Source;
                var skill = Text(evidence, "source_skill_key");
                var uid = Text(evidence, "buff_uid");
                if (skill.Length == 0 && id == Combo) skill = origin(evidence);
                // The loadout identifies the equipped weapon, not the origin of generic statuses.
                if (id == Combo && key.SourceCharacter == "chr_0033_camille" && skill.Length == 0)
                    return "连携 · " + TimelineSkills.Label("chr_0033_camille_combo_skill").Name;
                if (skill.Length == 0 && uid.Length > 0)
                {
                    var recordsForGrant = lookup[uid].Where(r => Text(r, "source_character_key") == key.SourceCharacter &&
                        Text(r, "target_actor_id") == key.TargetActor && Text(r, "event_key") == id).Take(2).ToArray();
                    if (recordsForGrant.Length == 1) skill = origin(recordsForGrant[0]);
                }
                var label = TimelineSkills.Label(skill, "", key.SourceCharacter);
                string category = SkillComposition.Category(id, SkillComposition.Category(skill, label.Category));
                string title = skill.Length == 0 || label.Name == "未知技能" ? "" : Clean(label.Name);
                return Join(category == "其他" ? "" : category, title);
            }
            var (kind, name) = Classify(episode, effect);
            var title = Join(owner, name);
            source = Clean(source);
            var detail = Join(owner, source, name);
            if (owner.Length == 0 && source.Length == 0) detail += "（记录未标明施加者）";
            TimelineBuff result = new(episode, title, detail, kind);
            if (result.IsCombo)
            {
                // Only the cast that spent the stack qualifies. Its child modifier can
                // remain alive long after cast end and is gated by the game's cast ID.
                var candidates = casts[(key.TargetCharacter, episode.End)]
                    .Select(cast => (Label: TimelineSkills.Label(Text(cast, "skill_key"), Text(cast, "skill_name"), key.TargetCharacter),
                        End: Number(cast, "end_ms_from_start"), Key: Text(cast, "skill_key")))
                    .Where(c => c.Label.Category is "战技" or "大招" or "终结" && c.End > episode.End).Distinct().ToArray();
                if (candidates is [var cast])
                    result = result with { EnhancedUntil = Math.Min(duration, cast.End), EnhancedSkill = Clean(cast.Label.Name), CastKey = cast.Key };
            }
            yield return result;
        }
    }

    // A team grant creates a pending instance on each recipient. Action 4 binds the
    // actual spender. All layers on that spender end together, including other providers.
    private static IEnumerable<BuffEpisode> ComboEpisodes(EvidenceObject[] records, double scale, double duration)
    {
        var pending = records.Where(row => Text(row, "event_key") == Combo).ToArray();
        if (pending.Length == 0) yield break;
        var byId = pending.ToLookup(row => (Text(row, "target_actor_id"), Text(row, "uid")));
        var ended = pending.Where(row => Text(row, "end_source") == "buff_end")
            .ToLookup(row => (Text(row, "target_actor_id"), Number(row, "raw_end_ts_ms")));
        var consumed = new Dictionary<EvidenceObject, double>(ReferenceEqualityComparer.Instance);
        foreach (var grant in records.Where(row => Text(row, "event_key") == Consumed))
        {
            var target = Text(grant, "target_actor_id");
            if (target.Length == 0) continue;
            foreach (var origin in Rows(grant.Get("origin_observations")))
            {
                if (Text(origin, "environmentType") != "Buff" || Number(origin, "actionId") != 4) continue;
                var uid = Text(origin, "environmentInstId");
                if (uid.Length == 0) continue;
                bool BeforeSpend(EvidenceObject row) => Number(row, "line_no") <= Number(grant, "line_no")
                    && row.Get("start_ms_from_battle") is not EvidenceNull
                    && Number(row, "start_ms_from_battle") <= Number(grant, "start_ms_from_battle");
                var candidates = byId[(target, uid)].Where(BeforeSpend).OrderByDescending(row => Number(row, "line_no"));
                if (candidates.FirstOrDefault() is not { } parent) continue;
                var time = Number(grant, "start_ms_from_battle") * scale;
                if (time < 0 || time > duration || grant.Get("start_ms_from_battle") is EvidenceNull) continue;
                var spend = Math.Round(time);
                consumed.TryAdd(parent, spend);
                if (Number(parent, "raw_end_ts_ms") is > 0 and var end)
                    foreach (var sibling in ended[(target, end)].Where(BeforeSpend)) consumed.TryAdd(sibling, spend);
            }
        }
        foreach (var group in consumed.Keys.GroupBy(row => (Key: new BuffTrackKey(Combo, Text(row, "source_character_key"),
            Text(row, "source_actor_id"), Text(row, "target_character_key"), Text(row, "target_actor_id")),
            End: consumed[row])))
        {
            var layers = group.OrderBy(row => Number(row, "line_no")).ToArray();
            var end = group.Key.End;
            var times = layers.Select(row => Math.Clamp(Math.Round(Number(row, "start_ms_from_battle") * scale), 0, end))
                .Order().ToArray();
            var states = times.Select((time, i) => new BuffDisplayState(time, i + 1 < times.Length ? times[i + 1] : end, i + 1, end, false)).ToArray();
            yield return new(group.Key.Key, times[0], end, states, layers);
        }
    }
}
