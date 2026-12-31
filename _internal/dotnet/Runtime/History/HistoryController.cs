using System.Collections.Concurrent;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Runtime.History;

public sealed record HistoryAnalysisItem(string Key, EvidenceObject? Snapshot, string? Error)
{
    internal EvidenceObject? Details { get; init; }
    internal bool Reused { get; init; }
    internal bool FromDisk { get; init; }
}
public sealed record HistoryNotification(string Kind, IReadOnlyList<string> Errors, bool OpenDetails = false,
    bool ResourceDetails = false, bool SupportDetails = false, bool SelfDetails = false);

/// <summary>Owner-thread state and disposable worker requests; stale tasks can never commit into a new selection.</summary>
public sealed partial class HistoryController(SettingsStore settings, HistoryIndex index, Func<HistoryRecord, CancellationToken, Task<EvidenceObject>> analyze,
    Func<string, bool>? isWriting = null) : IDisposable
{
    // Only the sealed production analyzer promises a detached result on every call.
    // Arbitrary delegates retain the defensive copy boundary of the public constructor.
    private HistoryProfile? profile;
    private readonly HistorySummaryCache summaries = new();
    internal int SummaryCacheHits { get; private set; }
    internal int DiskCacheHits { get; private set; }
    public HistoryController(SettingsStore settings, HistoryIndex index, HistoryAnalyzer analyzer, Func<string, bool>? isWriting = null)
        : this(settings, index, analyzer.AnalyzeAsync, isWriting) { profile = analyzer.Profile; }

    private sealed record Completion(string Kind, long Generation, IReadOnlyList<HistoryRecord> Records, IReadOnlyList<string> Errors,
        IReadOnlyList<HistoryAnalysisItem>? Analysis = null, bool OpenDetails = false, bool RestoreRemoved = false,
        bool ResourceDetails = false, bool SupportDetails = false, bool SelfDetails = false);
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly ConcurrentQueue<Completion> completions = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? analysisCancel;
    private long generation, listingGeneration, importGeneration;
    private bool closed, pendingDetails;
    private string? pendingLastKey;
    private string? logDirectory;
    private HistoryRecord? displayedSource;
    private EvidenceObject? displayedSummary, detailSnapshot;
    private List<HistoryRecord> rawRecords = [];
    private readonly Dictionary<string, IReadOnlyList<HistoryRecord>> traces = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> pending = new(StringComparer.Ordinal);
    private readonly HistoryListSelection selection = new();
    public IReadOnlyList<HistoryRecord> Records { get => selection.Records; private set => selection.Refresh(value); }
    public HistoryRecord? Record { get; private set; }
    public string? DisplayedKey { get; private set; }
    public bool RecordsPending { get; private set; }
    public bool ImportPending { get; private set; }
    public bool Busy => RecordsPending || ImportPending || pending.Count > 0;
    public IReadOnlyList<HistoryRecord> SelectedRecords => selection.Rows;
    public IReadOnlyList<string> PendingKeys => pending.ToArray();
    private void Owner()
    { if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("历史记录只能在所属线程提交"); }
    private void RefreshList()
    {
        var hidden = settings.Current.HiddenHistoryRecords.ToHashSet(StringComparer.Ordinal);
        Records = rawRecords.Concat(traces.Values.SelectMany(rows => rows)).Where(row => !hidden.Contains(row.Key)).OrderByDescending(row => row.StartedAtMs).ToArray();
    }
    public void Select(IEnumerable<string> keys, string? current = null)
    {
        Owner();
        if (selection.Select(keys, current) && pending.Count > 0) InvalidateAnalysis();
    }
    private IEnumerable<HistoryRecord> RestoreStatistics(IReadOnlyList<HistoryRecord> rows, HistoryProfile? policy, CancellationToken token)
    {
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            // Listing a battle must not count as using it for eviction, or retain its evidence in memory.
            yield return policy is not null && index.Reports.Read(row, policy, details: false, touch: false) is { } summary
                ? HistoryAnalyzer.ApplySummary(row, summary) : row;
        }
    }
    public Task RefreshAsync()
    {
        Owner(); if (closed) return Task.CompletedTask;
        var directory = HistoryIndex.ResolveLogDirectory(settings.Current.Service.LogDirectory, settings.Context);
        if (!string.Equals(logDirectory, directory, StringComparison.OrdinalIgnoreCase))
        { listingGeneration++; RecordsPending = false; rawRecords = []; logDirectory = directory; }
        RefreshList(); Task listing = Task.CompletedTask;
        if (!RecordsPending)
        {
            RecordsPending = true; var request = ++listingGeneration; var token = lifetime.Token; var policy = profile;
            listing = Task.Run(() =>
            {
                List<HistoryRecord> records = []; List<string> errors = [];
                HashSet<string> indexedFiles = new(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (Directory.Exists(directory))
                        foreach (var path in Directory.EnumerateFiles(directory, "session_*.ndjson", SearchOption.AllDirectories).OrderDescending(StringComparer.Ordinal))
                        {
                            token.ThrowIfCancellationRequested();
                            if (!indexedFiles.Add(path)) continue;
                            try
                            {
                                var rows = index.Records(path, cancellationToken: token);
                                records.AddRange(RestoreStatistics(rows, policy, token));
                                if (rows.FirstOrDefault()?.SessionSource is { } chain)
                                    foreach (var volume in chain.Volumes) indexedFiles.Add(volume.FilePath);
                            }
                            catch (Exception error) when (error is not OperationCanceledException) { errors.Add(Path.GetFileName(path) + ": " + error.Message); }
                        }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { errors.Add(error.Message); }
                completions.Enqueue(new("listing", request, records, errors));
            }, token);
        }
        var changed = settings.Current.ImportedTraceFiles.Where(path => Path.GetExtension(path).Equals(".jsonl", StringComparison.OrdinalIgnoreCase)
            || !traces.TryGetValue(path, out var rows) || rows.Count == 0 || !HistoryCatalog.SourcesUnchanged(rows[0])).ToArray();
        return Task.WhenAll(listing, ImportFilesAsync(changed, restoreRemoved: false));
    }
    public Task ImportFilesAsync(IEnumerable<string> paths, bool restoreRemoved = true)
    {
        Owner(); var files = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (closed || ImportPending || files.Length == 0) return Task.CompletedTask;
        ImportPending = true; var request = ++importGeneration; var token = lifetime.Token; var policy = profile;
        return Task.Run(() =>
        {
            List<HistoryRecord> records = []; List<string> errors = [];
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                try { records.AddRange(RestoreStatistics(index.Records(file, trace: true, token), policy, token)); }
                catch (Exception error) when (error is not OperationCanceledException) { errors.Add(Path.GetFileName(file) + ": " + error.Message); }
            }
            completions.Enqueue(new("import", request, records, errors, RestoreRemoved: restoreRemoved));
        }, token);
    }
    public IReadOnlyList<HistoryNotification> Drain()
    {
        Owner(); List<HistoryNotification> notifications = [];
        while (completions.TryDequeue(out var value))
        {
            if (closed) continue;
            if (value.Kind == "analysis")
            {
                if (value.Generation != generation) continue;
                pending.Clear(); pendingLastKey = null; var results = value.Analysis!;
                var updates = results.Where(row => row.Snapshot is not null).ToDictionary(row => row.Key, row => row.Snapshot!);
                rawRecords = rawRecords.Select(row => updates.TryGetValue(row.Key, out var snapshot) ? HistoryAnalyzer.ApplySummary(row, snapshot) : row).ToList();
                foreach (var path in traces.Keys.ToArray()) traces[path] = traces[path].Select(row => updates.TryGetValue(row.Key, out var snapshot) ? HistoryAnalyzer.ApplySummary(row, snapshot) : row).ToArray();
                RefreshList();
                var last = results[^1];
                var display = last.Snapshot == null ? null : selection.Find(last.Key);
                for (var i = 0; i < results.Count; i++)
                {
                    var item = results[i];
                    if (item.Snapshot is not { } summary) continue;
                    if (item.Reused) SummaryCacheHits++;
                    if (item.FromDisk) DiskCacheHits++;
                    var source = value.Records[i];
                    if (profile is not null) summaries.Store(source, profile, summary);
                    if (i != results.Count - 1 || display is null) continue;
                    Record = display;
                    DisplayedKey = item.Key;
                    displayedSource = source;
                    displayedSummary = summary;
                    detailSnapshot = item.Details;
                }
                notifications.Add(new(display == null ? "analysis-failed" : "analysis",
                    results.Select(row => row.Error).OfType<string>().ToArray(), display != null && value.OpenDetails,
                    value.ResourceDetails, value.SupportDetails, value.SelfDetails));
                continue;
            }
            else if (value.Kind == "listing")
            { if (value.Generation != listingGeneration) continue; RecordsPending = false; rawRecords = value.Records.ToList(); notifications.Add(new("listing", value.Errors)); }
            else
            {
                if (value.Generation != importGeneration) continue;
                ImportPending = false;
                foreach (var group in value.Records.GroupBy(row => row.FilePath, StringComparer.OrdinalIgnoreCase)) traces[group.Key] = group.ToArray();
                if (value.Records.Count > 0)
                {
                    var keys = value.Records.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
                    settings.Update(current => current with
                    {
                        ImportedTraceFiles = current.ImportedTraceFiles.Concat(value.Records.Select(row => row.FilePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                        HiddenHistoryRecords = value.RestoreRemoved ? current.HiddenHistoryRecords.Where(key => !keys.Contains(key)).ToArray() : current.HiddenHistoryRecords,
                    });
                }
                notifications.Add(new("import", value.Errors));
            }
            RefreshList();
        }
        return notifications;
    }
    public void Remove(IEnumerable<string> keys)
    {
        Owner(); var removed = keys.ToHashSet(StringComparer.Ordinal);
        if (removed.Contains(DisplayedKey ?? "") || Record is not null && removed.Contains(Record.Key) || pending.Overlaps(removed)) ReturnLive();
        summaries.Remove(removed);
        if (displayedSource is not null && removed.Contains(displayedSource.Key)) ReleaseDisplay();
        settings.Update(current => current with { HiddenHistoryRecords = current.HiddenHistoryRecords.Concat(removed.Order(StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToArray() }); RefreshList();
    }
    public string Rename(string path, string label)
    {
        Owner(); if (closed || Busy) throw new InvalidOperationException("请等待当前索引或分析结束后重命名");
        path = Path.GetFullPath(path); var destination = HistoryFiles.Rename(path, label, isWriting);
        if (destination == path) return path;
        rawRecords = rawRecords.Select(row => HistoryFiles.Relocate(row, path, destination)).ToList();
        foreach (var file in traces.Keys.ToArray()) traces[file] = traces[file].Select(row => HistoryFiles.Relocate(row, path, destination)).ToArray();
        if (traces.Remove(path, out var moved)) traces[destination] = moved;
        Record = Record is null ? null : HistoryFiles.Relocate(Record, path, destination);
        DisplayedKey = DisplayedKey is null ? null : HistoryFiles.RelocateKey(DisplayedKey, path, destination);
        summaries.Clear();
        if (displayedSource is not null) displayedSource = HistoryFiles.Relocate(displayedSource, path, destination);
        selection.Relocate(path, destination);
        detailSnapshot = RenameSource(detailSnapshot);
        displayedSummary = RenameSource(displayedSummary);
        EvidenceObject? RenameSource(EvidenceObject? snapshot)
        {
            if (snapshot?.Get("battle") is not EvidenceObject battle) return snapshot;
            var fields = battle.Fields.ToDictionary();
            foreach (var key in new[] { "source_file_name", "file_name" }) if (fields.GetValueOrDefault(key) is EvidenceText name && name.Value == Path.GetFileName(path)) fields[key] = new EvidenceText(Path.GetFileName(destination));
            var outer = snapshot.Fields.ToDictionary(); outer["battle"] = new EvidenceObject(fields); return new(outer);
        }
        index.Relocate(path, destination); settings.Update(current => HistoryFiles.Relocate(current, path, destination)); RefreshList(); return destination;
    }
    public void Dispose()
    {
        Owner(); if (closed) return; closed = true; lifetime.Cancel(); ReturnLive(); ReleaseCache(); listingGeneration++; importGeneration++;
        RecordsPending = ImportPending = false; lifetime.Dispose(); while (completions.TryDequeue(out _)) { }
    }
}
