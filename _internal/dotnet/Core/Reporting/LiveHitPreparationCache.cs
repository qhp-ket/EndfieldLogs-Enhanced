using System.Runtime.CompilerServices;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Effects;

namespace EndfieldLogs.Core.Reporting;

/// <summary>One live calculation's immutable static preparation; source revisions have distinct input identities.</summary>
internal sealed partial class LiveHitPreparationCache
{
    private object? owner;
    private EvidenceObject? loadouts;
    private readonly FrozenEvidence.Context snapshots = new();
    private ConditionalWeakTable<ReportHitInput, ReportHitInput> prepared = new();
    internal long PreparedHits { get; private set; }
    internal long ReusedHits { get; private set; }
    internal long ContextChanges { get; private set; }

    private BattleLoadoutResolver? resolver;
    private ReportLoadoutInput? captured, repaired;
    internal StaticBaselineBuilder.StaticInputs? Static { get; set; }

    internal ReportLoadoutInput Repair(BattleLoadoutResolver source, ReportLoadoutInput snapshot)
    {
        if (ReferenceEquals(captured, snapshot) && resolver == source) return repaired!;
        var next = source.Repair(snapshot.Groups, snapshot.Fallback);
        resolver = source;
        captured = snapshot;
        return repaired = new(next.Groups, next.Fallback);
    }

    internal bool Owns(ReportLoadoutInput input) => ReferenceEquals(repaired, input);

    internal void Begin(object builder, IReadOnlyDictionary<string, EvidenceObject> selected,
        IReadOnlyList<EvidenceObject>? abilityStates = null)
    {
        var fields = selected.ToDictionary(pair => pair.Key, pair => (EvidenceValue)pair.Value, StringComparer.Ordinal);
        if (abilityStates is { Count: > 0 }) fields["_ability_states"] = new EvidenceArray(abilityStates);
        EvidenceObject next = new(fields);
        if (ReferenceEquals(owner, builder) && loadouts is not null && EffectRecordCache.Same(loadouts, next)) return;
        owner = builder;
        snapshots.Clear();
        loadouts = (EvidenceObject)FrozenEvidence.Capture(next);
        prepared = new();
        ContextChanges++;
    }

    private object? previousToken;
    private long previousContext;
    private HashSet<string> observed = new(StringComparer.Ordinal);
    internal long SkippedPreparations { get; private set; }

    internal HashSet<string> Observed(IReadOnlyList<ReportHitInput> hits)
    {
        // Character identity is immutable for an ingested hit. A packet revision
        // only amends its observations. Never extend a set held by StaticInputs.
        var start = hits is LiveRows<ReportHitInput> batch && batch.Follows(previousToken) ? batch.AppendedAt : 0;
        var next = start > 0 ? new HashSet<string>(observed, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        for (var i = start; i < hits.Count; i++)
        {
            var key = HpText(hits[i].Evidence.Get("character_key"));
            if (key.StartsWith("chr_", StringComparison.Ordinal)) next.Add(key);
        }
        return observed = next;
    }

    internal IReadOnlyList<ReportHitInput> PrepareBatch(IReadOnlyList<ReportHitInput> hits,
        Func<ReportHitInput, ReportHitInput> calculate)
    {
        var batch = hits as LiveRows<ReportHitInput>;
        var shared = previousContext == ContextChanges && batch?.Follows(previousToken) == true
            ? batch.StablePrefix : 0;
        var inputs = new ReportHitInput[hits.Count - shared];
        SkippedPreparations += shared;
        ReusedHits += shared;
        for (var i = shared; i < hits.Count; i++) inputs[i - shared] = Prepare(hits[i], calculate);
        var result = AnnotateSuffix(inputs, shared);
        previousContext = ContextChanges;
        previousToken = batch?.Token;
        return result;
    }

    internal EvidenceObject? Loadout(string character) => loadouts?.Get(character) as EvidenceObject;

    internal ReportHitInput Prepare(ReportHitInput input, Func<ReportHitInput, ReportHitInput> calculate)
    {
        var immutable = FrozenEvidence.IsFrozenRoot(input.Evidence) && FrozenEvidence.IsFrozenNumbers(input.Baseline)
            && FrozenEvidence.IsFrozenNumbers(input.BasicAttributes) && FrozenEvidence.IsFrozenNumbers(input.Attributes);
        if (immutable && prepared.TryGetValue(input, out var saved)) { ReusedHits++; return saved; }
        var result = calculate(input);
        result = result with
        {
            Evidence = (EvidenceObject)snapshots.Capture(result.Evidence),
            Baseline = FrozenEvidence.CaptureNumbers(result.Baseline),
            BasicAttributes = FrozenEvidence.CaptureNumbers(result.BasicAttributes), Attributes = FrozenEvidence.CaptureNumbers(result.Attributes),
        };
        if (immutable) prepared.Add(input, result);
        PreparedHits++;
        return result;
    }
}
