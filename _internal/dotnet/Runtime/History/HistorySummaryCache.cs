using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.History;

internal sealed record HistoryProfile(ResourceFiles Files, TimeZoneInfo Zone, ResourceWeights? Weights,
    bool RetainResourceEvidence = false);

/// <summary>Owner-thread MRU of detached overlay summaries. Never holds hit evidence or an analyzer.</summary>
internal sealed class HistorySummaryCache
{
    internal const int Capacity = 32;
    // Quality evidence can contain thousands of blockers. Budget the object graph too,
    // including large strings. These units bound retention, not measured process bytes.
    internal const int WeightLimit = 128_000;
    private sealed record Entry(string Key, HistoryRecord Source, HistoryProfile Profile, EvidenceObject Summary, long Weight);
    private readonly List<Entry> entries = [];

    // A refreshed index can have the same battle key and first volume but different later volumes.
    public static bool SameSource(HistoryRecord left, HistoryRecord right) =>
        left.SourceSignature == right.SourceSignature && left.SourceStartLine == right.SourceStartLine
        && left.SourceEndLine == right.SourceEndLine && left.SourcePrefixSha256 == right.SourcePrefixSha256
        && left.ReferenceDate == right.ReferenceDate && left.IsTrace == right.IsTrace
        && (left.StructuredSource is { } trace ? right.StructuredSource is { } other && TraceVolumes.SameSources(trace, other)
            : right.StructuredSource is null)
        && (left.SessionSource is { } session ? right.SessionSource is { } next && SessionVolumes.SameSources(session, next)
            : right.SessionSource is null);

    public EvidenceObject? Find(HistoryRecord record, HistoryProfile profile)
    {
        var key = record.Key;
        var entry = entries.Find(entry => entry.Key == key && entry.Profile == profile);
        return entry is not null && SameSource(entry.Source, record) ? entry.Summary : null;
    }

    public void Store(HistoryRecord record, HistoryProfile profile, EvidenceObject summary)
    {
        var key = record.Key;
        var previous = entries.Find(entry => entry.Key == key && entry.Profile == profile);
        if (previous is not null) entries.Remove(previous);
        var weight = previous is not null && ReferenceEquals(previous.Summary, summary) ? previous.Weight : Weight(summary);
        if (weight > WeightLimit) return;
        while (entries.Count >= Capacity || entries.Sum(entry => entry.Weight) + weight > WeightLimit)
            entries.RemoveAt(0);
        entries.Add(new(key, record, profile, summary, weight));
    }

    private static long Weight(EvidenceValue value) => value switch
    {
        EvidenceObject obj => 1 + obj.Fields.Sum(pair => 1 + pair.Key.Length / 32 + Weight(pair.Value)),
        EvidenceArray array => 1 + array.Items.Sum(Weight),
        EvidenceText text => 1 + text.Value.Length / 32,
        _ => 1
    };

    public void Remove(HashSet<string> keys) => entries.RemoveAll(entry => keys.Contains(entry.Key));
    public void Clear() => entries.Clear();

    public static EvidenceObject Project(EvidenceObject snapshot)
    {
        var fields = snapshot.Fields.Where(pair => pair.Key is "battle" or "participants" or "resource_participants" or "resource_policy" or
            "snapshot_quality" or "quality_summary").ToDictionary();
        if (snapshot.Get("rdps_preflight") is EvidenceObject preflight)
            fields["rdps_preflight"] = new EvidenceObject(new Dictionary<string, EvidenceValue> { ["ok"] = preflight.Get("ok") });
        return (EvidenceObject)EvidenceJson.Clone(new EvidenceObject(fields));
    }
}
