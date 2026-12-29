using System.Globalization;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

/// <summary>One ordinary history report plus the last requested sparse resource projection.</summary>
public static class HistoryContributions
{
    private const string Input = "_resource_input", Changes = "_resource_credits";
    public const string Policy = "resource_policy", Participants = "resource_participants";

    internal static EvidenceObject AttachEvidence(EvidenceObject snapshot, ResourceEvidence evidence) =>
        new(new Dictionary<string, EvidenceValue>(snapshot.Fields)
        {
            [Input] = HistoryResourceEvidence.Capture(snapshot, evidence)
        });

    private static int Key(ResourceWeights weights) => weights.AttackerPercent * 8 +
        (weights.IncludeReactionTrigger ? 1 : 0) + (weights.IncludeSkillConverter ? 2 : 0) + (weights.IncludeMifuKaitian ? 4 : 0);

    public static bool Matches(EvidenceObject snapshot, ResourceWeights weights) =>
        snapshot.Get(Participants) is EvidenceArray && snapshot.Get(Policy) is EvidenceInteger key && key.Value == Key(weights);

    public static EvidenceObject Project(EvidenceObject report, ResourceWeights weights, CancellationToken token = default)
    {
        if (Matches(report, weights)) return report;
        if (report.Get(Input) is not EvidenceObject input) throw new InvalidDataException("当前报告没有附着贡献证据");
        var (evidence, rows) = HistoryResourceEvidence.Read(report, input, token);
        var alternate = evidence.Calculate(weights);
        var names = ((EvidenceArray)report.Get("participants")).Items.OfType<EvidenceObject>().ToDictionary(
            row => Text(row, "character_key"), row => Text(row, "character_name"), StringComparer.Ordinal);
        string Name(string key) => names.GetValueOrDefault(key, key);
        Dictionary<string, EvidenceValue> adjusted = new(StringComparer.Ordinal);
        foreach (var (index, credits) in alternate.ChangedHits)
        {
            token.ThrowIfCancellationRequested();
            var actor = Text(evidence.Ordinary.Hits[index].Evidence, "character_key");
            adjusted[rows[index].ToString(CultureInfo.InvariantCulture)] =
                ReportTimeline.Credits(credits, index, actor, alternate.Sources, Name);
        }
        var snapshot = alternate.Attach(report);
        var fields = (Dictionary<string, EvidenceValue>)snapshot.Fields;
        fields[Policy] = new EvidenceInteger(Key(weights));
        fields[Changes] = new EvidenceObject(adjusted);
        return snapshot;
    }

    /// <summary>Select a read-only timeline without changing the shared report or copying unchanged events.</summary>
    public static EvidenceObject View(EvidenceObject snapshot, bool experimental)
    {
        if (!snapshot.Fields.ContainsKey(Input)) return snapshot;
        var fields = new Dictionary<string, EvidenceValue>(snapshot.Fields);
        fields.Remove(Input); fields.Remove(Changes); fields.Remove(Policy); fields.Remove(Participants);
        if (experimental && snapshot.Get(Participants) is EvidenceArray participants &&
            snapshot.Get(Changes) is EvidenceObject credits && snapshot.Get("timeline_events") is EvidenceArray timeline)
        {
            fields["participants"] = participants;
            fields["resource_attribution_enabled"] = new EvidenceBoolean(true);
            if (credits.Fields.Count > 0)
            {
                var events = timeline.Items.ToArray();
                foreach (var (key, changes) in credits.Fields)
                {
                    int index = int.Parse(key, CultureInfo.InvariantCulture);
                    var row = (EvidenceObject)events[index];
                    events[index] = new EvidenceObject(new Dictionary<string, EvidenceValue>(row.Fields)
                        { ["rdps_contributions"] = changes });
                }
                fields["timeline_events"] = new EvidenceArray(events);
            }
        }
        return (EvidenceObject)EvidenceJson.TakeReadOnlyOwnership(new EvidenceObject(fields));
    }
}
