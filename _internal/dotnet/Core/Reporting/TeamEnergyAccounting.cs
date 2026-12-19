using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;

namespace EndfieldLogs.Core.Reporting;

/// <summary>Display-only accounting in native ATB points. One standard skill bar is 100 points.</summary>
public sealed class TeamEnergyAccounting(ResourceFiles files, SkillIdentityCatalog identities)
{
    private readonly Lazy<EvidenceObject?> skills = new(() =>
        (files.ReadRelative("data/local_semantics/team_energy_rules.json") as EvidenceObject)?.Get("skills") as EvidenceObject);

    private static string Text(EvidenceObject row, string key) => (row.Get(key) as EvidenceText)?.Value ?? "";
    private sealed class Totals
    {
        public double Spent, Recovered, Refunded, HeavyExecution;
        public EvidenceObject Export() => BuffEvidence.Object(("spent", new EvidenceReal(Spent)),
            ("recovered", new EvidenceReal(Recovered)), ("refunded", new EvidenceReal(Refunded)),
            ("heavy_execution", new EvidenceReal(HeavyExecution)));
    }

    // Both recovery and refunds arrive as AddValue. A cost alone does not imply a refund:
    // e.g. the vanguard's normal skill restores energy based on consumed vulnerability.
    private static bool Refund(string skill) => skill is "chr_0039_mimino_normal_skill" or "chr_0031_mifu_normalskill_1"
        || skill.StartsWith("chr_0031_mifu_normalskill_1_", StringComparison.Ordinal)
        || skill.Contains("atb_return", StringComparison.Ordinal) || skill.Contains("atb_refund", StringComparison.Ordinal)
        || skill.StartsWith("chr_0006_wolfgd_passive_", StringComparison.Ordinal)
        || skill.StartsWith("chr_0023_antal_potential_", StringComparison.Ordinal)
        || skill.Contains("_normal_skill", StringComparison.Ordinal) && ActorIdentity.CharacterKey(skill) is
            "chr_0002_endminm" or "chr_0003_endminf" or "chr_0006_wolfgd" or "chr_0014_aurora" or
            "chr_0016_laevat" or "chr_0017_yvonne" or "chr_0020_meurs" or "chr_0023_antal" or
            "chr_0026_lastrite" or "chr_0027_tangtang" or "chr_0028_wulfa" or "chr_0030_zhuangfy";

    internal EvidenceObject Attach(EvidenceObject snapshot, BattleReportAnalysisResult analysis, bool summary)
    {
        if (analysis.Lifecycle.Window is not { } window || snapshot.Get("participants") is not EvidenceArray participants)
            return snapshot;
        var totals = new Dictionary<string, Totals>(StringComparer.Ordinal);
        foreach (var row in participants.Items.OfType<EvidenceObject>())
            if (Text(row, "character_key") is { Length: > 0 } key) totals.TryAdd(key, new());
        List<(long Stamp, int Line, EvidenceObject Event)>? events = summary ? null : [];
        var any = false;
        void Add(long stamp, int line, string actor, string skill, string kind, double amount)
        {
            if (!totals.TryGetValue(actor, out var total) || stamp < window.StartMs || stamp > window.EndMs
                || !double.IsFinite(amount) || amount <= 0) return;
            if (kind == "spent") total.Spent += amount;
            else if (kind == "refunded") total.Refunded += amount;
            else if (kind == "heavy_execution") total.HeavyExecution += amount;
            else total.Recovered += amount;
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
            var skill = Text(cast, "skill");
            if (skills.Value is not { } costs) continue;
            if (costs.Get(skill) is not EvidenceObject)
                skill = identities.CanonicalSkill(skill, actor) ?? skill;
            if (costs.Get(skill) is not EvidenceObject rule || !SkillIdentityCatalog.CharacterFamilyMatches(actor, ActorIdentity.CharacterKey(skill))) continue;
            var cost = rule.Get("cost") switch { EvidenceReal n => n.Value, EvidenceInteger n => (double)n.Value, _ => 0 };
            Add((long)stamp.Value, cast.Get("line_no") is EvidenceInteger line ? (int)line.Value : 0, actor, skill, "spent", cost);
        }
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
            var kind = refund ? "refunded" : identities.IsHeavyOrExecution(skill) ? "heavy_execution" : "recovered";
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
