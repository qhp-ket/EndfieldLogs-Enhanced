using System.Runtime.InteropServices;
using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;
using EndfieldLogs.Core.Reporting;

namespace EndfieldLogs.Core.Realtime;

public sealed partial class LiveAllocationCache
{
    private List<ReportHitInput> ownedReports = [];
    private ReportHitInput[]? assembledInputs;
    private int identicalInputs, stableReports;
    internal long BulkReusedHits { get; private set; }

    // While joining effect results to their baseline, prove a contiguous immutable
    // input/output prefix. Only the exact array produced here can redeem this proof.
    internal ReportHitInput[] AssembleSummary(IReadOnlyList<ReportHitInput> prepared, IReadOnlyList<EvidenceObject> evidence)
    {
        var hits = new ReportHitInput[prepared.Count];
        var limit = Math.Min(previous.Count, ownedReports.Count);
        identicalInputs = 0;
        for (var i = 0; i < hits.Length; i++)
        {
            var hit = prepared[i];
            hits[i] = ReferenceEquals(hit.Evidence, evidence[i]) ? hit : hit with { Evidence = evidence[i] };
            if (i != identicalInputs || i >= limit) continue;
            var entry = previous[i];
            if (entry.InputReflexive && ReferenceEquals(entry.Input, hits[i]) &&
                ReferenceEquals(entry.OwnedInput, hit.Evidence) && ReferenceEquals(entry.OwnedReport, ownedReports[i]) &&
                ReferenceEquals(entry.OwnedOutput, ownedReports[i].Evidence))
                identicalInputs++;
        }
        return assembledInputs = hits;
    }

    // Cumulative maxima stay monotone even when hit timestamps do not.
    private int BeforeCutoff(int count, EvidenceValue cutoff)
    {
        var start = 0;
        while (start < count)
        {
            var middle = start + (count - start) / 2;
            if (EffectIdentity.CompareKeys(previous[middle].MaxTime, cutoff) >= 0) count = middle;
            else start = middle + 1;
        }
        return start;
    }

    internal int CopyStableReports(List<ReportHitInput> hits)
    {
        if (stableReports == 0) return 0;
        current.AddRange(CollectionsMarshal.AsSpan(previous)[..stableReports]);
        hits.AddRange(CollectionsMarshal.AsSpan(ownedReports)[..stableReports]);
        reused += stableReports;
        totalReused += stableReports;
        BulkReusedHits += stableReports;
        return stableReports;
    }

    internal bool NeedsInk(IReadOnlyList<ReportHitInput> hits, IReadOnlyList<EvidenceObject>? records, int unchanged)
    {
        if (ink != null || records?.Any(row => row.Get("event_key") is EvidenceText { Value: InkProvenanceStream.Buff }) == true)
            return true;
        for (var i = unchanged; i < hits.Count; i++)
            if (hits[i].Evidence.Get("skill_key") is EvidenceText { Value: InkProvenanceStream.Explosion }) return true;
        return false;
    }
}
