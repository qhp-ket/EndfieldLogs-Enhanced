using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;

namespace EndfieldLogs.Core.Reporting;

/// <summary>One live stream's immutable BUFF projections; snapshots own their reference array.</summary>
internal sealed class LiveBuffProjectionCache
{
    private BuffInstanceState? owner;
    private readonly Dictionary<BuffRecord, int> indices = new(ReferenceEqualityComparer.Instance);
    private readonly List<EvidenceObject> projections = [];
    private readonly FrozenEvidence.Context snapshots = new();
    private long structureRevision;
    internal long ProjectedRecords { get; private set; }
    internal long ReusedRecords { get; private set; }
    internal long StructureResets { get; private set; }

    private object? lastSummary;
    private readonly Dictionary<string, List<int>> byUid = new(StringComparer.Ordinal);

    internal LiveRows<EvidenceObject> CaptureSummary(BuffInstanceState state, PacketObservationState packets)
    {
        var previous = lastSummary;
        var start = projections.Count;
        var reset = previous == null || structureRevision != state.TrackProjectionChanges().StructureRevision;
        HashSet<int> changed = [];
        var rows = CaptureCore(state, changed);
        if (reset) { changed.Clear(); start = 0; byUid.Clear(); previous = null; }
        var uids = packets.ChangedModifierUids ??= new(StringComparer.Ordinal);
        foreach (var uid in uids)
            if (byUid.TryGetValue(uid, out var matches)) changed.UnionWith(matches);
        uids.Clear();
        for (var i = start; i < rows.Length; i++)
        {
            var uid = state.Records[i].Uid;
            if (!byUid.TryGetValue(uid, out var matches)) byUid[uid] = matches = [];
            matches.Add(i);
        }
        LiveRows<EvidenceObject> result = new(rows, previous, start, [.. changed]);
        lastSummary = result.Token;
        return result;
    }

    internal EvidenceObject[] Capture(BuffInstanceState state)
    {
        // A full capture drains the same change set. Rebuild the summary index on return.
        lastSummary = null;
        byUid.Clear();
        return CaptureCore(state, null);
    }

    private EvidenceObject[] CaptureCore(BuffInstanceState state, HashSet<int>? changed)
    {
        if (owner is not null && !ReferenceEquals(owner, state)) throw new InvalidOperationException("Live BUFF cache belongs to another stream");
        owner = state;
        var changes = state.TrackProjectionChanges();
        if (structureRevision != changes.StructureRevision)
        {
            indices.Clear();
            projections.Clear();
            snapshots.Clear();
            structureRevision = changes.StructureRevision;
            StructureResets++;
        }
        var projected = 0;
        for (var index = projections.Count; index < state.Records.Count; index++)
        {
            var record = state.Records[index];
            indices.Add(record, index);
            projections.Add(Project(record));
            changes.Dirty.Remove(record);
            projected++;
        }
        foreach (var record in changes.Dirty)
            if (indices.TryGetValue(record, out var index))
            {
                changed?.Add(index);
                projections[index] = Project(record);
                projected++;
            }
        changes.Dirty.Clear();
        ProjectedRecords += projected;
        ReusedRecords += projections.Count - projected;
        return projections.ToArray();
    }

    private EvidenceObject Project(BuffRecord record) => (EvidenceObject)snapshots.Capture(BuffReportEvidence.Project(record));
}
