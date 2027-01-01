using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;

namespace EndfieldLogs.Core.Reporting;

/// <summary>One serialized live engine's projections; late packet observations invalidate only their hit.</summary>
internal sealed class LiveHitProjectionCache
{
    private sealed record Entry(long PacketRevision, ReportHitInput Input)
    {
        internal ReportHitInput? SummaryInput;
    }
    private static readonly EvidenceObject SummaryFields = (EvidenceObject)FrozenEvidence.Capture(
        new EvidenceObject(new Dictionary<string, EvidenceValue> { ["dynamic_bb_observations"] = new EvidenceArray([]) }));
    private readonly Dictionary<DamageHit, Entry> entries = new(ReferenceEqualityComparer.Instance);
    private readonly FrozenEvidence.Context snapshots = new();
    private PartyObservationState? party;
    private long revision;
    private ReportLoadoutInput? loadout;

    internal ReportLoadoutInput CaptureLoadout(BattleIngestionStream stream)
    {
        // Groups, skills and fallback rows are revised on the ingestion owner.
        if (loadout == null || party != stream.Party || revision != stream.Party.LoadoutRevision)
        {
            loadout = ReportLoadoutInput.Capture(stream);
            party = stream.Party;
            revision = party.LoadoutRevision;
        }
        return loadout;
    }

    private readonly HashSet<int> changed = [];
    private HitObservationState? streamOwner;
    private object? lastToken;
    private ReportHitInput[] projected = [];
    internal long InspectedHits { get; private set; }

    // Ingestion appends hits. Only evidence on an already registered packet can
    // revise a prior projection, including a conflict retracting an earlier value.
    internal LiveRows<ReportHitInput> CaptureSummary(HitObservationState state)
    {
        if (streamOwner != null && streamOwner != state) throw new InvalidOperationException("Hit cache belongs to another stream");
        streamOwner = state;
        var hits = state.Hits;
        var start = projected.Length;
        var rows = hits.Count == start && changed.Count == 0 ? projected : new ReportHitInput[hits.Count];
        if (!ReferenceEquals(rows, projected)) projected.CopyTo(rows, 0);
        foreach (var index in changed) rows[index] = CaptureImmutable(hits[index]);
        ReusedHits += start - changed.Count;
        InspectedHits += hits.Count - start + changed.Count;
        for (var index = start; index < hits.Count; index++)
        {
            hits[index].Packet.Track(changed, index);
            rows[index] = CaptureImmutable(hits[index]);
        }
        LiveRows<ReportHitInput> result = new(rows, lastToken, start, [.. changed]);
        lastToken = result.Token;
        projected = rows;
        changed.Clear();
        return result;
    }

    internal long ProjectedHits { get; private set; }
    internal long ReusedHits { get; private set; }

    internal ReportHitInput Capture(DamageHit hit)
    {
        var input = Get(hit).Input;
        return input with { Evidence = FrozenEvidence.MutableRoot(input.Evidence) };
    }

    internal ReportHitInput CaptureImmutable(DamageHit hit)
    {
        var entry = Get(hit);
        return entry.SummaryInput ??= entry.Input with { Evidence = FrozenEvidence.MergeRoot(entry.Input.Evidence, SummaryFields) };
    }

    private Entry Get(DamageHit hit)
    {
        if (!entries.TryGetValue(hit, out var entry) || entry.PacketRevision != hit.Packet.Revision)
        {
            var input = ReportHitInput.Capture(hit);
            entry = new(hit.Packet.Revision, input with
            {
                Evidence = (EvidenceObject)snapshots.Capture(input.Evidence),
                Baseline = FrozenEvidence.CaptureNumbers(input.Baseline),
                BasicAttributes = FrozenEvidence.CaptureNumbers(input.BasicAttributes), Attributes = FrozenEvidence.CaptureNumbers(input.Attributes),
            });
            entries[hit] = entry;
            ProjectedHits++;
        }
        else ReusedHits++;
        return entry;
    }
}
