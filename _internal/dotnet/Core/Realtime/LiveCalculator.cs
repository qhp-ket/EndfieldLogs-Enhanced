using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;

namespace EndfieldLogs.Core.Realtime;

// Accepts an owned capture at a publication boundary. No timeline, full report,
// history payload or per-view hit details are built on this path.
internal sealed class LiveCalculator(ReportLifecycle lifecycle, ReportCalculation rules, ReportParticipants participants,
    BattleLoadoutResolver? loadouts, ReportExport? export, TeamEnergyAccounting? energy)
{
    internal EvidenceObject? Calculate(BattleReportInput input, string text, CancellationToken token, LiveAllocationCache cache)
    {
        token.ThrowIfCancellationRequested();
        if (export == null) throw new InvalidOperationException("The summary projection must be configured");
        var source = input.Calculation;
        if (loadouts != null)
            source = source with { Baseline = source.Baseline with
                { Loadouts = cache.HitPreparation.Repair(loadouts, source.Baseline.Loadouts) } };
        var prepared = ReportSourcePreparation.PrepareOwned(source, input.Sources, summaryCache: cache.SourcePreparation);
        var selected = lifecycle.Select(prepared.Calculation, input.Timing, text);
        var counters = participants.PrepareOwned(input.Participants, selected.Input.Baseline.Hits, selected.Input.Records,
            selected.RebuildTotals, cache.ParticipantCounters);
        var ledger = rules.CalculateOwned(selected, text, token, cache, summary: true).Calculation;
        var players = ledger == null ? new ReportParticipantProjection([], [])
            : participants.Project(counters, ledger.Baseline.Loadouts, ledger.Totals, selected.DurationMs);
        BattleReportAnalysis.AttachAccounting(players, ledger, prepared, energy);
        cache.ResourceEvidence = ledger?.Evidence;
        BattleReportAnalysisResult result = new(selected, prepared.Sources, ledger, players, null, input.Metadata);
        var snapshot = export.BuildSummary(result, cache.Maxima, cache.HitAccounting);
        token.ThrowIfCancellationRequested();
        if (snapshot == null) return null;
        return energy?.Attach(snapshot, result, summary: true) ?? snapshot;
    }
}
