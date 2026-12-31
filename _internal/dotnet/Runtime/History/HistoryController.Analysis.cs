using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;

namespace EndfieldLogs.Runtime.History;

public sealed partial class HistoryController
{
    private void InvalidateAnalysis()
    { analysisCancel?.Cancel(); analysisCancel?.Dispose(); analysisCancel = null; generation++; pending.Clear(); pendingLastKey = null; }
    private volatile ResourceWeights? overlayDemand;
    private bool pendingResourceDetails, pendingSupportDetails, pendingSelfDetails;

    // A timeline consumes one projection at open time. Only visible historical results need an ongoing subscription.
    public Task SetResourceDemand(ResourceWeights? demand)
    {
        Owner();
        overlayDemand = demand;
        if (closed || demand is null || pending.Count != 0 || DisplayedKey is null || profile?.RetainResourceEvidence != true ||
            displayedSummary != null && HistoryContributions.Matches(displayedSummary, demand)) return Task.CompletedTask;
        return LoadAsync([DisplayedKey]);
    }

    public Task LoadAsync(IEnumerable<string> keys, bool openDetails = false, bool resourceDetails = false, bool supportDetails = false, bool selfDetails = false)
    {
        Owner(); if (closed) return Task.CompletedTask;
        var requests = keys.Distinct(StringComparer.Ordinal).Select(selection.Find).OfType<HistoryRecord>()
            .Select(row => row with { Players = row.Players.ToArray() }).ToArray();
        if (requests.Length == 0) return Task.CompletedTask;
        InvalidateAnalysis(); analysisCancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        pendingDetails = openDetails;
        pendingResourceDetails = openDetails && resourceDetails && profile?.RetainResourceEvidence == true;
        pendingSupportDetails = openDetails && supportDetails && profile?.RetainResourceEvidence == true;
        pendingSelfDetails = openDetails && selfDetails && profile?.RetainResourceEvidence == true;
        var timelineView = AttributionView.Select(pendingResourceDetails, pendingSupportDetails, pendingSelfDetails);
        var preferences = settings.Current.Service.ResourceWeights;
        var token = analysisCancel.Token; var request = generation; pendingLastKey = requests[^1].Key; pending.UnionWith(requests.Select(row => row.Key));
        var run = analyze;
        var policy = profile;
        // Disk entries are keyed by immutable inputs. Only Drain can publish into the active view or memory cache.
        var full = policy is not null && MatchesDisplay(requests[^1]) ? detailSnapshot : null;
        var reusable = requests.Select((row, i) =>
        {
            if (policy is null) return null;
            if (i == requests.Length - 1)
            {
                if (full is not null) return displayedSummary;
                if (openDetails) return null;
            }
            return summaries.Find(row, policy);
        }).ToArray();
        return Task.Run(async () =>
        {
            List<HistoryAnalysisItem> results = [];
            try
            {
                for (var position = 0; position < requests.Length; position++)
                {
                    var record = requests[position];
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var signature = Signature(record.FilePath);
                        var summary = reusable[position];
                        var last = position == requests.Length - 1;
                        var details = last ? full : null;
                        // Multi-selection only displays the last battle. The other rows only need ordinary statistics.
                        ResourceWeights? Requested()
                        {
                            if (!last || policy?.RetainResourceEvidence != true) return null;
                            var overlay = overlayDemand;
                            return timelineView == AttributionViews.Ordinary ? overlay : (overlay ?? preferences) with
                                { Views = timelineView | (overlay?.Views ?? AttributionViews.Ordinary) };
                        }
                        var needsDetails = last && openDetails;
                        var saved = summary is null && policy is not null ? index.Reports.Read(record, policy, needsDetails) : null;
                        EvidenceObject? computed = null;
                        if (saved is not null)
                        {
                            summary = needsDetails ? HistorySummaryCache.Project(saved) : saved;
                            if (needsDetails) details = saved;
                        }
                        if (details is null && summary != null && Requested() is { } desired &&
                            !HistoryContributions.Matches(summary, desired))
                        {
                            saved = index.Reports.Read(record, policy!, details: true);
                            details = saved;
                            if (details is null) summary = null;
                        }
                        if (summary is null)
                        {
                            computed = await run(record, token).ConfigureAwait(false);
                            summary = HistorySummaryCache.Project(computed);
                            if (last) details = policy is null ? (EvidenceObject)EvidenceJson.Clone(computed) : computed;
                        }
                        if (details != null && Requested() is { } weights && !HistoryContributions.Matches(details, weights))
                        {
                            details = computed = HistoryContributions.Project(details, weights, token);
                            summary = HistorySummaryCache.Project(details);
                        }
                        // A later change of overlay policy can share these rows across workers and
                        // open timelines. Protect them once before publishing the first view.
                        if (details != null && (openDetails || policy?.RetainResourceEvidence == true))
                            details = (EvidenceObject)EvidenceJson.TakeReadOnlyOwnership(details);
                        token.ThrowIfCancellationRequested();
                        if (signature != Signature(record.FilePath) || !HistoryCatalog.SourcesUnchanged(record)) throw new InvalidDataException("日志在分析时发生变化，请刷新记录后重试");
                        if (computed is not null && policy is not null)
                            index.Reports.Store(record, policy, summary, computed, token);
                        results.Add(new(record.Key, summary, null)
                        { Details = details, Reused = reusable[position] is not null, FromDisk = saved is not null });
                    }
                    catch (Exception error) when (error is not OperationCanceledException) { results.Add(new(record.Key, null, error.Message)); }
                }
                token.ThrowIfCancellationRequested(); completions.Enqueue(new("analysis", request, requests, [], results, openDetails,
                    ResourceDetails: timelineView.UsesResources(),
                    SupportDetails: timelineView.UsesSupport(), SelfDetails: timelineView.UsesSelf()));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }, CancellationToken.None);
    }
    private static HistoryFileSignature? Signature(string path)
    { try { return HistoryFileSignature.Read(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; } }
    private bool MatchesDisplay(HistoryRecord record) => displayedSource is { } source && source.Key == record.Key
        && HistorySummaryCache.SameSource(source, record);
    private EvidenceObject? ValidSnapshot(HistoryRecord record) => MatchesDisplay(record)
        && HistoryCatalog.SourcesUnchanged(record) ? detailSnapshot : null;
    public EvidenceObject? CachedSnapshot(HistoryRecord record) => ValidSnapshot(record) is { } snapshot
        ? (EvidenceObject)EvidenceJson.Clone(HistoryContributions.View(snapshot, experimental: false)) : null;
    public EvidenceObject? ReadSnapshot() => DisplayedKey is not null && Record is not null && Record.Key == DisplayedKey ? CachedSnapshot(Record) : null;
    /// <summary>Shared recursively read-only detail data; public editable reads keep their copy boundary.</summary>
    public EvidenceObject? ReadOnlySnapshot(bool resourceDetails = false, bool supportDetails = false, bool selfDetails = false)
    {
        Owner();
        if (DisplayedKey is null || Record is null || Record.Key != DisplayedKey || ValidSnapshot(Record) is not { } snapshot) return null;
        // Legacy analyzers can still provide a mutable report on summary-only loads.
        detailSnapshot = (EvidenceObject)EvidenceJson.TakeReadOnlyOwnership(snapshot);
        return HistoryContributions.View(detailSnapshot, resourceDetails, supportDetails, selfDetails);
    }
    /// <summary>Independent home/overlay data, projected before cloning; full evidence stays in the detail cache.</summary>
    public EvidenceObject? ReadSummarySnapshot()
    {
        if (displayedSummary is null || Record is null || Record.Key != DisplayedKey || !MatchesDisplay(Record)
            || !HistoryCatalog.SourcesUnchanged(Record)) return null;
        return (EvidenceObject)EvidenceJson.Clone(displayedSummary);
    }
    public void ReturnLive() { Owner(); InvalidateAnalysis(); Record = null; DisplayedKey = null; }
    public Task ReplaceAnalyzerAsync(HistoryAnalyzer analyzer)
    {
        Owner();
        var keys = pending.Count > 0 ? pending.OrderBy(key => key == pendingLastKey).ToArray()
            : DisplayedKey is { } key ? [key] : Array.Empty<string>();
        var open = pending.Count > 0 && pendingDetails;
        InvalidateAnalysis();
        ReleaseDisplay();
        profile = analyzer.Profile;
        analyze = analyzer.AnalyzeAsync;
        // Keep displaying the previous summary until the replacement is ready.
        return LoadAsync(keys, open, pendingResourceDetails, pendingSupportDetails, pendingSelfDetails);
    }
    private void ReleaseDisplay() { displayedSource = null; displayedSummary = detailSnapshot = null; }
    public void ReleaseDetails() { Owner(); detailSnapshot = null; }
    public void ReleaseCache() { Owner(); ReleaseDisplay(); summaries.Clear(); }
}
