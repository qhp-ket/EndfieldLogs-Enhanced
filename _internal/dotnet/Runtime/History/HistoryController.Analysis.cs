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
            HistoryAnalysisItem[] results = new HistoryAnalysisItem[requests.Length];
            try
            {
                // Only production structured records share a reader. Read in source order,
                // keep original positions for the displayed row, detail demand and errors.
                var groups = Enumerable.Range(0, requests.Length).GroupBy(i =>
                    batchAnalyzer == null ? null : requests[i].StructuredSource, ReferenceEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    using Batch batch = new(index.Reports, group.Key != null, token);
                    try
                    {
                        IEnumerable<int> ordered = batch.Structured ? group.OrderBy(i => requests[i].SourceStartLine) : group;
                        foreach (var position in ordered)
                            await Analyze(position, batch).ConfigureAwait(false);
                        batch.Commit(requests[group.First()]);
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        foreach (var position in group)
                            results[position] = new(requests[position].Key, null, error.Message);
                    }
                }

                async Task Analyze(int position, Batch batch)
                {
                    var record = requests[position];
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var signature = batch.Structured ? null : Signature(record.FilePath);
                        var writing = WritingSession(record);
                        // The active writer owns the file exclusively for writing. Only
                        // committed, digest-bound single-volume rows survive appends.
                        var cacheable = !writing || record.HasSessionPrefix;
                        var summary = cacheable ? reusable[position] : null;
                        var last = position == requests.Length - 1;
                        var details = last && cacheable ? full : null;
                        // Multi-selection only displays the last battle. The other rows only need ordinary statistics.
                        ResourceWeights? Requested()
                        {
                            if (!last || policy?.RetainResourceEvidence != true) return null;
                            var overlay = overlayDemand;
                            return timelineView == AttributionViews.Ordinary ? overlay : (overlay ?? preferences) with
                                { Views = timelineView | (overlay?.Views ?? AttributionViews.Ordinary) };
                        }
                        var needsDetails = last && openDetails;
                        var saved = cacheable && summary is null && policy is not null ? index.Reports.Read(record, policy, needsDetails) : null;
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
                            if (batch.Structured)
                                computed = batchAnalyzer!.AnalyzeSelected(record, batch.Select(record), token);
                            else computed = await run(record, token).ConfigureAwait(false);
                            summary = HistorySummaryCache.Project(computed);
                            if (last) details = policy is null ? (EvidenceObject)EvidenceJson.Clone(computed) : computed;
                        }
                        if (details != null && Requested() is { } weights && !HistoryContributions.Matches(details, weights, timelineView))
                        {
                            details = computed = HistoryContributions.Project(details, weights, token, timelineView);
                            summary = HistorySummaryCache.Project(details);
                        }
                        // A later change of overlay policy can share these rows across workers and
                        // open timelines. Protect them once before publishing the first view.
                        if (details != null && (openDetails || policy?.RetainResourceEvidence == true))
                            details = (EvidenceObject)EvidenceJson.TakeReadOnlyOwnership(details);
                        token.ThrowIfCancellationRequested();
                        if (!batch.Structured && !(writing && Readable(record)) &&
                            (signature != Signature(record.FilePath) || !HistoryCatalog.SourcesUnchanged(record)))
                                throw new InvalidDataException("日志在分析时发生变化，请刷新记录后重试");
                        if (cacheable && computed is not null && policy is not null)
                            batch.Stage(record, policy, summary, computed);
                        results[position] = new(record.Key, summary, null)
                        { Details = details, Reused = cacheable && reusable[position] is not null && computed is null && saved is null, FromDisk = saved is not null };
                    }
                    catch (Exception error) when (error is not OperationCanceledException) { results[position] = new(record.Key, null, error.Message); }
                }
                token.ThrowIfCancellationRequested(); completions.Enqueue(new("analysis", request, requests, [], results, openDetails,
                    ResourceDetails: timelineView.UsesResources(),
                    SupportDetails: timelineView.UsesSupport(), SelfDetails: timelineView.UsesSelf()));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }, CancellationToken.None);
    }

    // A catalog chain is the unit of validation. Do not resolve the directory
    // and re-read every volume header once per battle in a large selection.
    private sealed class Batch(HistoryReportCache reports, bool structured, CancellationToken token) : IDisposable
    {
        private readonly HistoryReportCache.Writes writes = new(reports);
        private StructuredSelection? source;
        internal bool Structured => structured;
        internal SelectedHistoryEvents Select(HistoryRecord record) => (source ??= new(record, token)).Next(record);

        internal void Stage(HistoryRecord record, HistoryProfile profile, EvidenceObject summary, EvidenceObject report)
        {
            writes.Stage(record, profile, summary, report, token);
            if (!structured) writes.Commit();
        }

        internal void Commit(HistoryRecord record)
        {
            if (source != null) source.Verify();
            else if (structured && !HistoryCatalog.SourcesUnchanged(record))
                throw new InvalidDataException("日志在分析时发生变化，请刷新记录后重试");
            token.ThrowIfCancellationRequested();
            writes.Commit();
        }

        public void Dispose() { source?.Dispose(); writes.Dispose(); }
    }

    private static HistoryFileSignature? Signature(string path)
    { try { return HistoryFileSignature.Read(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; } }
    // The writer denies other writers. A freshly analyzed selection also validates
    // the SHA-256 prefix through its final row, independently of later appends.
    private bool WritingSession(HistoryRecord record) => record.SessionSource is { } session &&
        record.SourcePrefixSha256.Length > 0 && isWriting?.Invoke(session.Volumes[^1].FilePath) == true;
    private bool Readable(HistoryRecord record) => WritingSession(record)
        ? Signature(record.SessionSource!.Volumes[^1].FilePath) is { } file &&
            file.ByteSize >= record.SessionSource.Volumes[^1].Signature.ByteSize
        : HistoryCatalog.SourcesUnchanged(record);

    private bool MatchesDisplay(HistoryRecord record) => displayedSource is { } source && source.Key == record.Key
        && HistorySummaryCache.SameSource(source, record);
    private EvidenceObject? ValidSnapshot(HistoryRecord record) => MatchesDisplay(record)
        && Readable(record) ? detailSnapshot : null;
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
            || !Readable(Record)) return null;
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
