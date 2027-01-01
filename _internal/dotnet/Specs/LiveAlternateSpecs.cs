using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    // Split existing full-calculation fixtures between a resource grant and
    // consumption. Restoring the same checkpoint must not spend it a second time.
    private static void CheckResourceFork(Action<bool, string> check, DamageShareResult sample,
        IReadOnlyList<EvidenceObject> records, int line, int time, IReadOnlyList<EvidenceObject>? signals = null)
    {
        var cache = new LiveAlternateCache();
        var owner = Text(sample.Hits[0].Evidence, "character_key");
        var filler = Hit("ordinary", owner);
        var fields = (Dictionary<string, EvidenceValue>)filler.Fields;
        fields["line_no"] = new EvidenceInteger(line);
        fields["ts_ms"] = new EvidenceInteger(time);
        var prefix = Enumerable.Repeat(sample.Hits[0] with { Evidence = (EvidenceObject)FrozenEvidence.Capture(filler) }, 32).ToArray();
        var rows = signals ?? [];
        ResourceEvidence Batch(bool consume)
        {
            ReportHitInput[] hits = consume ? [.. prefix, sample.Hits[0]] : prefix;
            var ledger = sample with { Hits = hits, Totals = sample.Totals.ToDictionary(p => p.Key, p => p.Value * hits.Length) };
            return new(ledger, new(hits, false),
                consume ? records : records.Where(row => Number(row, "line_no") < line).ToArray(),
                consume ? rows : rows.Where(row => Number(row, "line_no") < line).ToArray());
        }
        cache.Summary(Batch(false), ResourceWeights.Default, AttributionViews.Resource);
        var evidence = Batch(true);
        var cold = evidence.Calculate(ResourceWeights.Default, true);
        check(cold.Totals.Count > sample.Totals.Count, $"A resource transfer is present in the {owner} checkpoint fixture");
        for (int correction = 0; correction < 3; correction++)
        {
            cache.Invalidate(prefix.Length);
            var view = cache.Summary(evidence, ResourceWeights.Default, AttributionViews.Resource);
            check(cache.ResumedAt == prefix.Length && view.Totals.Count == cold.Totals.Count &&
                cold.Totals.All(p => view.Totals.TryGetValue(p.Key, out var total) && Math.Abs(p.Value - total) < 1e-7),
                $"Repeated correction {correction} preserves the independent stock of {owner}");
        }
    }

    private static void CheckInstanceFork(Action<bool, string> check)
    {
        ResourceProvenance current = new();
        current.Observe(Row(Guard, Provider, 1, 10, end: 100));
        current.Observe(Row(Crush, "chr_admin", 2, 100, uid: "77", end: 120, bb: """{"count":1}"""));
        var saved = current.Fork();
        current.Observe(Row(Guard, Other, 3, 101, end: 105));
        current.Observe(Row(Crush, "chr_admin", 4, 105, uid: "77", end: 120, bb: """{"count":1}"""));
        var hit = Hit(Crush);
        ((Dictionary<string, EvidenceValue>)hit.Fields)["ts_ms"] = new EvidenceInteger(105);
        check(saved.Direct(hit)?.Owners is [Provider] && current.Direct(hit)?.Owners is [Other] &&
            saved.Effect(4) is null && current.Effect(4)?.Owners is [Other],
            "An overwritten instance and newly bound effect stay outside an earlier checkpoint");
        var restored = saved.Fork();
        restored.Observe(Row(Guard, Other, 3, 101, end: 105));
        restored.Observe(Row(Crush, "chr_admin", 5, 105, uid: "78", end: 120, bb: """{"count":1}"""));
        check(saved.Effect(5) is null && current.Effect(5) is null && restored.Effect(5)?.Owners is [Other] &&
            restored.Direct(hit)?.Owners is [Provider], "Replaying a sibling branch does not mutate the saved instance map");
    }

    private static void LiveProjections(Action<bool, string> check)
    {
        CheckInstanceFork(check);
        var cache = new LiveAlternateCache();
        var actor = "chr_admin";
        var all = new ResourceWeights { Views = AttributionView.Alternatives.Aggregate((a, b) => a | b) };
        var seed = Ordinary(Hit(Crush));
        ReportHitInput Strike(int line, string key = "ordinary")
        {
            var hit = Hit(key);
            ((Dictionary<string, EvidenceValue>)hit.Fields)["line_no"] = new EvidenceInteger(line);
            return seed.Hits[0] with { Evidence = (EvidenceObject)FrozenEvidence.Capture(hit) };
        }
        var hits = Enumerable.Range(3, 32).Select(i => Strike(i)).ToList();
        List<EvidenceObject> rows = [Row(Guard, Provider, 1, 10, uid: "1", end: 100)];
        List<EvidenceObject> signals = [];
        ResourceStamp[] stamps = [new(1, 1, 1, 9)];
        AlternateContributions Verify(int unchanged, ResourceWeights demand, string reason)
        {
            cache.Invalidate(unchanged);
            var ordinary = seed with
            {
                Hits = hits.ToArray(), Totals = seed.Totals.ToDictionary(p => p.Key, p => p.Value * hits.Count)
            };
            var evidence = new ResourceEvidence(ordinary, new(ordinary.Hits, false), rows.ToArray(), signals.ToArray(), stamps);
            AlternateContributions? first = null;
            foreach (var request in demand.Requested())
            {
                var expected = evidence.Calculate(request, true);
                var actual = cache.Summary(evidence, demand, request.Views);
                first ??= actual;
                check(expected.Totals.Count == actual.Totals.Count && expected.Totals.All(pair =>
                    actual.Totals.TryGetValue(pair.Key, out var total) && Math.Abs(pair.Value - total) < 1e-7 &&
                    expected.Sources.Total(pair.Key, pair.Value) == actual.Sources.Total(pair.Key, total)),
                    $"Incremental projection matches the independent full calculation: {reason}, {request.Views}");
            }
            return first!;
        }

        var snapshot = Verify(0, all, "open guard");
        check(cache.SupportPasses == 2, "Support and combined policies share a pass per ordinary or self root");
        check(cache.ResolvedHits == 32 && cache.ProjectedHits == 32, "Seven views advance one shared resource ledger");
        rows.Add(Row(Crush, actor, 35, 100, uid: "77", end: 120, bb: """{"count":1}"""));
        hits.Add(Strike(36, Crush));
        stamps = [.. stamps, new(35, 1, 35, 99), new(36, 1, 36, 99)];
        var spent = Verify(32, all, "spend after checkpoint");
        check(cache.ResolvedHits == 33 && spent.Totals[Provider] == 50000 && !snapshot.Totals.ContainsKey(Provider),
            "A one-hit suffix consumes opening resources once and leaves prior reports detached");
        for (int i = 0; i < 3; i++)
        {
            rows[1] = Row(Crush, actor, 35, 100, uid: "77", end: 120, bb: i % 2 == 0 ? """{"count":2}""" : """{"count":1}""");
            Verify(33, all, "revised consumption");
            check(cache.ResumedAt == 32, "Repeated corrections reuse the same pre-consumption checkpoint");
        }
        var resolved = cache.ResolvedHits;
        var projected = cache.ProjectedHits;
        Verify(33, all with { Views = AttributionViews.Resource }, "narrow demand");
        Verify(33, all, "restore demand");
        check(cache.ResolvedHits == resolved && cache.ProjectedHits == projected, "Switching views retains dormant totals");
        Verify(33, all with { AttackerPercent = 20, DirectPercent = 70 }, "payout change");
        Verify(33, all, "restore payout");
        check(cache.ResolvedHits == resolved, "Payout changes reuse immutable per-hit provenance");
        var metadata = rows[1].Fields.ToDictionary();
        metadata["packet_modifier_last_seen_ts_ms"] = new EvidenceInteger(900);
        rows[1] = new(metadata);
        Verify(33, all, "observation watermark");
        check(cache.ResumedAt == 33, "Refreshing a modifier watermark is not a second consumption");
        signals.Add(Row(Guard, Other, 2, 10, uid: "2", end: 100));
        Verify(33, all, "late layer before committed hits");
        check(cache.ResumedAt == 0, "A late signal predating the first checkpoint rewinds the resource cursor");
        stamps = [.. stamps, new(37, 1, 34, 99)];
        hits.Add(Strike(37, Crush));
        Verify(33, all, "late operation");
        check(cache.ResumedAt == 0, "An older operation can renumber an already visited clock slot");
        stamps = [new(1, 1, 1, 9), new(35, 2, 1, 99), new(36, 2, 2, 99), new(37, 2, 3, 99)];
        Verify(34, all, "session boundary");
        Verify(34, all with { AttackerPercent = 100, DirectPercent = 0 }, "disabled transfer");
        Verify(34, all with { AttackerPercent = 0, DirectPercent = 100 }, "maximum transfer");
        Verify(34, all with { Views = AttributionViews.Support }, "no resource subscriber");
        cache.Invalidate(2);
        hits[2] = Strike(20, Crush);
        Verify(34, all with { Views = AttributionViews.Support }, "skipped updates");
        check(cache.ResumedAt <= 2, "Dormant subscriptions retain the earliest revision, not the latest one");

        rows.Clear();
        signals.Clear();
        hits.Clear();
        stamps = [];
        cache = new();
        for (int batch = 0; batch < 10; batch++)
        {
            var count = hits.Count;
            for (int i = 0; i < 32; i++) hits.Add(Strike(hits.Count + 1));
            Verify(count, ResourceWeights.Default, "ordered resources");
        }
        check(cache.ResolvedHits == hits.Count && cache.Rewinds == 0,
            "Ordered batches resolve every hit just once across checkpoint eviction");
        hits[285] = Strike(286, Crush);
        Verify(285, ResourceWeights.Default, "recent change");
        check(cache.ResumedAt == 256 && cache.Rewinds == 1,
            "A changed hit resumes at the latest intact block, not the previous projection's end");
        hits[32] = Strike(33, Crush);
        Verify(32, ResourceWeights.Default, "revision beyond bounded checkpoints");
        check(cache.ResumedAt == 0 && cache.Rewinds == 2,
            "An older revision rebuilds from the beginning after its checkpoint has expired");
    }
}
