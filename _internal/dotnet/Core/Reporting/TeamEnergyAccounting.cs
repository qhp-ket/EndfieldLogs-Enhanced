using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Resources;

namespace EndfieldLogs.Core.Reporting;

/// <summary>Display-only accounting in native ATB points. One standard skill bar is 100 points.</summary>
public sealed class TeamEnergyAccounting(ResourceFiles files, SkillIdentityCatalog identities)
{
    private readonly Lazy<EvidenceObject?> skills = new(() =>
        (files.ReadRelative("data/local_semantics/team_energy_rules.json") as EvidenceObject)?.Get("skills") as EvidenceObject);

    private static string Text(EvidenceObject row, string key) => (row.Get(key) as EvidenceText)?.Value ?? "";
    // Both recovery and refunds arrive as AddValue. A cost alone does not imply a refund:
    // e.g. the vanguard's normal skill restores energy based on consumed vulnerability.
    private static bool Refund(string skill) => skill is "chr_0039_mimino_normal_skill" or "chr_0031_mifu_normalskill_1"
        or "buff_chr_0023_antal_tageffect" or "buff_chr_0032_lizhiyan_combo_skill_seal2"
        or "buff_chr_0032_lizhiyan_combo_skill_seal_bunshin_end_listener"
        || skill.StartsWith("chr_0031_mifu_normalskill_1_", StringComparison.Ordinal)
        || skill.Contains("atb_return", StringComparison.Ordinal) || skill.Contains("atb_refund", StringComparison.Ordinal)
        || skill.StartsWith("chr_0006_wolfgd_passive_", StringComparison.Ordinal)
        || skill.StartsWith("chr_0023_antal_potential_", StringComparison.Ordinal)
        || skill.Contains("_normal_skill", StringComparison.Ordinal) && ActorIdentity.CharacterKey(skill) is
            "chr_0002_endminm" or "chr_0003_endminf" or "chr_0006_wolfgd" or "chr_0014_aurora" or
            "chr_0016_laevat" or "chr_0017_yvonne" or "chr_0020_meurs" or "chr_0023_antal" or
            "chr_0021_whiten" or "chr_0026_lastrite" or "chr_0027_tangtang" or "chr_0028_wulfa" or
            "chr_0030_zhuangfy" or "chr_0034_typhoea" or "chr_0035_liino" or "chr_0038_purrche";

    private const string Pograni = "chr_0029_pograni_normal_skill";

    // 73–76 restore 5/15/25/35 once. Potential 1 adds a separate 15 on two or
    // more targets before hit 88. A lone 15 is ambiguous, even with two targets.
    private static HashSet<long> MultiTargetSwings(IReadOnlyList<ReportHitInput> hits)
    {
        Dictionary<(long, string), string> firstTargets = [];
        HashSet<long> multiple = [];
        foreach (var hit in hits)
        {
            var row = hit.Evidence;
            if (Text(row, "skill_key") != Pograni || ResourceRules.Number(row, "action_id") != 88) continue;
            var id = Text(row, "event_inst_id");
            var target = Text(row, "target_actor_id");
            if (id is "" or "0" or "unknown" || target is "" or "0" or "unknown") continue;
            var stamp = (long)ResourceRules.Number(row, "ts_ms");
            if (!firstTargets.TryAdd((stamp, id), target) && firstTargets[(stamp, id)] != target)
                multiple.Add(stamp);
        }
        return multiple;
    }

    // Only mark private display casts. A free-use buff can cover more than one observed start,
    // but waives only the first one, even in a live snapshot without the buff's end yet.
    internal void BindFreeCasts(PreparedReportSources prepared, IReadOnlyList<EvidenceObject> participants)
    {
        if (!participants.Any(row => Text(row, "character_key") == Qingting.Actor)) return;
        Queue<EvidenceObject>? markers = null;
        foreach (var cast in prepared.Sources.Casts)
        {
            if (Text(cast, "source_character_key") != Qingting.Actor || cast.Get("line_no") is not EvidenceInteger line) continue;
            var skill = Text(cast, "skill");
            if (skill != Qingting.UltSkill && identities.CanonicalSkill(skill, Qingting.Actor) != Qingting.UltSkill) continue;
            markers ??= new(prepared.Calculation.Records.Where(buff => Text(buff, "event_key") == Qingting.Free
                && Text(buff, "target_character_key") == Qingting.Actor && buff.Get("line_no") is EvidenceInteger)
                .OrderBy(buff => ((EvidenceInteger)buff.Get("line_no")).Value));
            if (markers.Count == 0) break;
            EvidenceObject? latest = null;
            while (markers.TryPeek(out var marker) && ((EvidenceInteger)marker.Get("line_no")).Value <= line.Value)
                latest = markers.Dequeue();
            if (latest != null && ReportSourcePreparation.DuringBuff(latest, cast))
                ((Dictionary<string, EvidenceValue>)cast.Fields)["energy_cost_waived"] = new EvidenceBoolean(true);
        }
    }

    internal EvidenceObject Attach(EvidenceObject snapshot, BattleReportAnalysisResult analysis, bool summary)
    {
        if (analysis.Lifecycle.Window is not { } window || snapshot.Get("participants") is not EvidenceArray participants)
            return snapshot;
        var totals = new Dictionary<string, TeamEnergyTotals>(StringComparer.Ordinal);
        foreach (var row in participants.Items.OfType<EvidenceObject>())
            if (Text(row, "character_key") is { Length: > 0 } key) totals.TryAdd(key, new());
        List<(long Stamp, int Line, EvidenceObject Event)>? events = summary ? null : [];
        var any = false;
        void Add(long stamp, int line, string actor, string skill, string kind, double amount)
        {
            if (!totals.TryGetValue(actor, out var total) || stamp < window.StartMs || stamp > window.EndMs
                || !double.IsFinite(amount) || amount <= 0) return;
            total.Add(kind, amount);
            any = true;
            events?.Add((stamp, line, BuffEvidence.Object(
                ("ts_ms_from_start", new EvidenceInteger(analysis.Lifecycle.OffsetMs(stamp))),
                ("line_no", new EvidenceInteger(line)), ("character_key", new EvidenceText(actor)),
                ("skill_key", new EvidenceText(skill)), ("kind", new EvidenceText(kind)), ("amount", new EvidenceReal(amount)))));
        }

        foreach (var cast in analysis.Sources.Casts)
        {
            var actor = Text(cast, "source_character_key");
            if (!totals.ContainsKey(actor) || cast.Get("ts_ms") is not EvidenceInteger stamp) continue;
            if (cast.Get("energy_cost_waived") is EvidenceBoolean { Value: true })
            {
                // A confirmed free cast is a known zero, even before the first paid skill.
                if (stamp.Value >= window.StartMs && stamp.Value <= window.EndMs) any = true;
                continue;
            }
            var skill = Text(cast, "skill");
            if (skills.Value is not { } costs) continue;
            if (costs.Get(skill) is not EvidenceObject)
                skill = identities.CanonicalSkill(skill, actor) ?? skill;
            if (costs.Get(skill) is not EvidenceObject rule || !SkillIdentityCatalog.CharacterFamilyMatches(actor, ActorIdentity.CharacterKey(skill))) continue;
            var cost = rule.Get("cost") switch { EvidenceReal n => n.Value, EvidenceInteger n => (double)n.Value, _ => 0 };
            Add((long)stamp.Value, cast.Get("line_no") is EvidenceInteger line ? (int)line.Value : 0, actor, skill, "spent", cost);
        }
        AtbObservation? previousSwing = null;
        HashSet<long>? multipleTargets = null;
        foreach (var gain in analysis.Sources.EnergyGains)
        {
            // The ATB owner is the controlled character, often not the skill's caster.
            var origin = identities.CanonicalPacketSkill(gain.OriginalSource);
            var source = identities.CanonicalPacketSkill(gain.Source);
            var originalActor = ActorIdentity.CharacterKey(origin);
            var sourceActor = ActorIdentity.CharacterKey(source);
            var actor = originalActor ?? sourceActor;
            if (actor is null || gain.Delta is not { } amount) continue;
            if (!totals.ContainsKey(actor) && totals.ContainsKey("chr_9000_endmin") &&
                SkillIdentityCatalog.CharacterFamilyMatches("chr_9000_endmin", actor)) actor = "chr_9000_endmin";
            var skill = originalActor is null ? source : origin;
            var refund = Refund(skill) || sourceActor == actor && Refund(source);
            if (skill == Pograni)
            {
                if (amount == 15 && previousSwing is { Delta: 5 or 15 or 25 or 35 } first
                    && first.TimestampMs == gain.TimestampMs && first.ClientTickMs == gain.ClientTickMs)
                    refund = (multipleTargets ??= MultiTargetSwings(analysis.Calculation?.Hits ?? [])).Contains(gain.TimestampMs);
                previousSwing = refund ? null : gain;
            }
            var heavy = identities.AttackIsHeavyOrExecution(skill) == true
                || sourceActor == originalActor && source != skill && identities.AttackIsHeavyOrExecution(source) == true;
            var kind = heavy ? "heavy_execution" : refund ? "refunded" : "recovered";
            Add(gain.TimestampMs, gain.LineNumber, actor, skill, kind, amount);
        }
        if (!any) return snapshot;
        var fields = snapshot.Fields.ToDictionary();
        fields["participants"] = new EvidenceArray(participants.Items.Select(item =>
            item is EvidenceObject row && totals.TryGetValue(Text(row, "character_key"), out var total)
                ? new EvidenceObject(new Dictionary<string, EvidenceValue>(row.Fields) { ["energy"] = total.Export() }) : item).ToArray());
        if (events != null) fields["energy_events"] = new EvidenceArray(events.OrderBy(x => x.Stamp).ThenBy(x => x.Line)
            .Select(x => (EvidenceValue)x.Event).ToArray());
        return new(fields);
    }
}
