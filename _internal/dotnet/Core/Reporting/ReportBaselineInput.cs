using EndfieldLogs.Core.Ingestion;

namespace EndfieldLogs.Core.Reporting;

/// <summary>Capture hit and equipment evidence together before dispatching baseline preparation.</summary>
public sealed record ReportBaselineInput(ReportLoadoutInput Loadouts,IReadOnlyList<ReportHitInput> Hits,
    IReadOnlyDictionary<string,HashSet<string>> ActiveSuits)
{
    internal AbilityPanel[] AbilityPanels { get; init; } = [];

    public static ReportBaselineInput Capture(BattleIngestionStream stream) =>
        Capture(stream, stream.Hits.Hits.Select(ReportHitInput.Capture).ToArray());

    internal static ReportBaselineInput Capture(BattleIngestionStream stream, IReadOnlyList<ReportHitInput> hits,
        ReportLoadoutInput? snapshot = null) => new(snapshot ?? ReportLoadoutInput.Capture(stream), hits,
        stream.Party.ActiveSuits.ToDictionary(pair=>pair.Key,pair=>new HashSet<string>(pair.Value,StringComparer.Ordinal),StringComparer.Ordinal))
        { AbilityPanels = AbilityPanel.Capture(stream.Entities) };
}
