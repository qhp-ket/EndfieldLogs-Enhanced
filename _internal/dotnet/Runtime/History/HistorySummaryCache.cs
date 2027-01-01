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
        left.SourceStartLine == right.SourceStartLine
        && left.SourceEndLine == right.SourceEndLine && left.SourcePrefixSha256 == right.SourcePrefixSha256
        && left.ReferenceDate == right.ReferenceDate && left.IsTrace == right.IsTrace
        && (left.StructuredSource is { } trace ? right.StructuredSource is { } other && TraceVolumes.SameSources(trace, other)
            : right.StructuredSource is null)
        && (left.HasSessionPrefix && right.HasSessionPrefix
            ? left.SessionSource!.Volumes[0].Header == right.SessionSource!.Volumes[0].Header &&
                string.Equals(left.FilePath, right.FilePath, StringComparison.OrdinalIgnoreCase)
            : left.SourceSignature == right.SourceSignature &&
                (left.SessionSource is { } session ? right.SessionSource is { } next && SessionVolumes.SameSources(session, next)
                    : right.SessionSource is null));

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
        var fields = snapshot.Fields.Where(pair => pair.Key is "battle" or "participants" or
            "snapshot_quality" or "quality_summary").ToDictionary();
        foreach (var view in AttributionView.Alternatives)
            foreach (var key in new[] { view.Participants(), view.Prefix() + "_policy" })
                if (snapshot.Fields.TryGetValue(key, out var value)) fields[key] = value;
        if (snapshot.Get("rdps_preflight") is EvidenceObject preflight)
            fields["rdps_preflight"] = new EvidenceObject(new Dictionary<string, EvidenceValue> { ["ok"] = preflight.Get("ok") });
        var summary = (EvidenceObject)EvidenceJson.Clone(new EvidenceObject(fields));
        // The overlay needs the pools, never the term ledger. Only trim the
        // detached copy, keeping every attribution view in the report intact.
        foreach (var (name, value) in summary.Fields)
        {
            if (!name.EndsWith("participants", StringComparison.Ordinal) || value is not EvidenceArray players) continue;
            foreach (var player in players.Items.OfType<EvidenceObject>())
            {
                if (player.Get("rdmg_sources") is not EvidenceObject sources || sources.Get("items") is not EvidenceObject items) continue;
                foreach (var pool in items.Fields.Values.OfType<EvidenceObject>())
                    ((Dictionary<string, EvidenceValue>)pool.Fields).Remove("terms");
            }
        }
        return summary;
    }
}
