using EndfieldLogs.Core.Allocation;
using System.Globalization;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Reporting;

/// <summary>One ordinary history report plus sparse projections for requested attribution views.</summary>
public static class HistoryContributions
{
    private const string Input = "_resource_input";
    public const string Policy = "resource_policy", Participants = "resource_participants";

    internal static EvidenceObject AttachEvidence(EvidenceObject snapshot, ResourceEvidence evidence) =>
        new(new Dictionary<string, EvidenceValue>(snapshot.Fields)
        {
            [Input] = HistoryResourceEvidence.Capture(snapshot, evidence)
        });

    private static string Changes(AttributionViews view) => "_" + view.Prefix() + "_credits";
    private static string PolicyKey(AttributionViews view) => view.Prefix() + "_policy";
    private static int Key(ResourceWeights weights) =>
        (!weights.Views.UsesSupport() ? 0 : Math.Clamp(weights.DirectPercent, 0, 100) * 1024) +
        weights.AttackerPercent * 8 +
        (weights.IncludeReactionTrigger ? 1 : 0) + (weights.IncludeSkillConverter ? 2 : 0) + (weights.IncludeMifuKaitian ? 4 : 0);

    public static bool Matches(EvidenceObject snapshot, ResourceWeights weights, AttributionViews details = AttributionViews.Ordinary) =>
        weights.Requested().All(policy => MatchesView(snapshot, policy, details));

    private static bool MatchesView(EvidenceObject snapshot, ResourceWeights policy, AttributionViews details) =>
        ((details & policy.Views) == 0 || snapshot.Get(Changes(policy.Views)) is EvidenceObject) &&
        snapshot.Get(policy.Views.Participants()) is EvidenceArray &&
        snapshot.Get(PolicyKey(policy.Views)) is EvidenceInteger key && key.Value == Key(policy);

    public static EvidenceObject Project(EvidenceObject report, ResourceWeights weights, CancellationToken token = default,
        AttributionViews? details = null)
    {
        var requestedDetails = details ?? weights.Views;
        if (Matches(report, weights, requestedDetails)) return report;
        if (report.Get(Input) is not EvidenceObject input) throw new InvalidDataException("当前报告没有附着贡献证据");
        var (evidence, rows) = HistoryResourceEvidence.Read(report, input, token);
        var missing = weights.Requested().Where(p => !MatchesView(report, p, requestedDetails)).ToArray();
        var summaries = weights with { Views = missing.Aggregate(AttributionViews.Ordinary,
            (mask, p) => mask | (p.Views & ~requestedDetails)) };
        LiveAlternateCache? shared = summaries.Views == AttributionViews.Ordinary ? null : new();
        foreach (var policy in missing)
        {
            token.ThrowIfCancellationRequested();
            var full = (requestedDetails & policy.Views) != 0;
            var alternate = full ? evidence.Calculate(policy) : evidence.Summary(policy, out _, shared, summaries);
            report = ProjectView(report, policy, evidence, rows, alternate, full, token);
        }
        return report;
    }

    private static EvidenceObject ProjectView(EvidenceObject report, ResourceWeights weights,
        ResourceEvidence evidence, int[] rows, AlternateContributions alternate, bool full, CancellationToken token)
    {
        var snapshot = alternate.Attach(report, weights.Views);
        var fields = (Dictionary<string, EvidenceValue>)snapshot.Fields;
        fields[PolicyKey(weights.Views)] = new EvidenceInteger(Key(weights));
        if (!full)
        {
            fields.Remove(Changes(weights.Views));
            return snapshot;
        }
        var names = ((EvidenceArray)report.Get("participants")).Items.OfType<EvidenceObject>().ToDictionary(
            row => Text(row, "character_key"), row => Text(row, "character_name"), StringComparer.Ordinal);
        string Name(string key) => names.GetValueOrDefault(key, key);
        Dictionary<string, EvidenceValue> adjusted = new(StringComparer.Ordinal);
        Dictionary<string, EvidenceValue> arts = [];
        foreach (var (index, credits) in alternate.ChangedHits)
        {
            token.ThrowIfCancellationRequested();
            var actor = Text(evidence.Ordinary.Hits[index].Evidence, "character_key");
            var key = rows[index].ToString(CultureInfo.InvariantCulture);
            if (alternate.SelfHits is { } hits && (hits[index].Evidence.Get("status_arts") is EvidenceArray ||
                evidence.Ordinary.Hits[index].Evidence.Get("status_arts") is EvidenceArray))
                arts[key] = hits[index].Evidence.Get("status_arts");
            adjusted[key] =
                ReportTimeline.Credits(credits, index, actor, alternate.Sources, Name);
        }
        if (arts.Count > 0) fields["_self_statuses"] = new EvidenceObject(arts);
        fields[Changes(weights.Views)] = new EvidenceObject(adjusted);
        return snapshot;
    }

    /// <summary>Select a read-only timeline without changing the shared report or copying unchanged events.</summary>
    public static EvidenceObject View(EvidenceObject snapshot, bool experimental, bool support = false, bool self = false)
    {
        if (!snapshot.Fields.ContainsKey(Input)) return snapshot;
        var fields = new Dictionary<string, EvidenceValue>(snapshot.Fields);
        fields.Remove(Input);
        foreach (var alternative in AttributionView.Alternatives)
        {
            fields.Remove(Changes(alternative));
            fields.Remove(PolicyKey(alternative));
            fields.Remove(alternative.Participants());
        }
        fields.Remove("_self_statuses");
        var view = AttributionView.Select(experimental, support, self);
        if (view != AttributionViews.Ordinary && snapshot.Get(view.Participants()) is EvidenceArray participants &&
            snapshot.Get(Changes(view)) is EvidenceObject credits && snapshot.Get("timeline_events") is EvidenceArray timeline)
        {
            fields["participants"] = participants;
            if (experimental) fields["resource_attribution_enabled"] = new EvidenceBoolean(true);
            var p = support ? (100 - (int)((EvidenceInteger)snapshot.Get(PolicyKey(view))).Value / 1024) / 100d : 1;
            if (self) fields["self_attribution_enabled"] = new EvidenceBoolean(true);
            if (support) fields["support_attribution_enabled"] = new EvidenceBoolean(true);
            if (credits.Fields.Count > 0)
            {
                var events = timeline.Items.ToArray();
                foreach (var (key, changes) in credits.Fields)
                {
                    int index = int.Parse(key, CultureInfo.InvariantCulture);
                    var row = (EvidenceObject)events[index];
                    var adjusted = new Dictionary<string, EvidenceValue>(row.Fields) { ["rdps_contributions"] = changes };
                    if (self && snapshot.Get("_self_statuses") is EvidenceObject replacements &&
                        replacements.Fields.TryGetValue(key, out var value))
                    {
                        if (value is EvidenceArray) adjusted["status_arts"] = value;
                        else adjusted.Remove("status_arts");
                    }
                    if (p != 1 && adjusted.GetValueOrDefault("status_arts") is EvidenceArray statuses)
                        adjusted["status_arts"] = SupportAllocation.Details(statuses, p);
                    events[index] = new EvidenceObject(adjusted);
                }
                fields["timeline_events"] = new EvidenceArray(events);
            }
        }
        return (EvidenceObject)EvidenceJson.TakeReadOnlyOwnership(new EvidenceObject(fields));
    }
}
