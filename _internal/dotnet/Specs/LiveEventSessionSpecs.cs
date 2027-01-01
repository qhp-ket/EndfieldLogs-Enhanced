using EndfieldLogs.Core.Resources;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Realtime;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Realtime;
using EndfieldLogs.Runtime.Tracing;

internal static class LiveEventSessionSpecs
{
    private static readonly long Start = new DateTimeOffset(2026, 10, 29, 23, 59, 59, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static EvidenceObject Obj(string json) => (EvidenceObject)EvidenceJson.Parse(json);
    private static EvidenceObject Value(int count) => new(new Dictionary<string, EvidenceValue> { ["count"] = new EvidenceInteger(count) });
    private static int Count(EvidenceObject? value) => value?.Get("count") is EvidenceInteger count ? (int)count.Value : -1;
    private static T Get<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
    private static void Complete(Task task) => task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
    private static void Wait(ManualResetEventSlim barrier)
    { if (!barrier.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Structured session barrier"); }
    private static LiveBattleSession Session(Func<LiveEventCalculation> factory, LiveSessionOptions? options = null) =>
        new(() => (_, _, _) => throw new InvalidOperationException("Structured input used the legacy calculator"),
            options, eventCalculatorFactory: factory);
    private static TraceEvent Event(int seq, long timestamp, string type, string data)
    {
        var captured = TraceValueProjection.Capture(Obj(data));
        var fields = ((EvidenceObject)captured.Value).Fields.ToDictionary(); fields["legacy_layout"] = captured.Layout;
        return new(seq, timestamp, type, new(fields), Obj("{}"));
    }
    private static TraceEvent Damage(int seq, long timestamp) => Event(seq, timestamp, "damage", $$$$"""
        {"hit_seq":{{{{seq}}}},"actors":{"attacker":"chr_0001_test","target":"eny_0001_test"},
         "action":{"skill":"chr_0001_test_normal_skill"},"amounts":{"value":-100,"current_hp":900},
         "blackboards":{"dynamic":[],"calculation":[]},"evidence":{"presence":{}}}
        """);
    private static TraceEvent Timer(int seq, long timestamp, string phase, bool official = true) => Event(seq, timestamp,
        official ? "official_timer" : "battle_timer", $$"""{"phase":"{{phase}}","source":"synthetic","game_id":"challenge"}""");

    public static void Run(Action<bool, string> check)
    {
        SuffixesAndOwnership(check);
        ConcurrentAndReset(check);
        FailureAndCancellation(check);
        PublicationAndDemand(check);
        ResourceRefresh(check);
        SharedEventOwnership(check);
        Production(check);
    }

    private static void SuffixesAndOwnership(Action<bool, string> check)
    {
        List<(LiveEventBatch Batch, LiveObserverClock? Observer)> requests = [];
        using var session = Session(() => (batch, observer, _) =>
        { requests.Add((batch, observer)); return Value(batch.AfterEvidenceIndex + batch.Events.Count); });
        session.FeedEvents([Timer(1, Start, "start"), Damage(2, Start + 100)]);
        check(Count(Get(session.SnapshotAsync())) == 2 && requests[0].Batch is { AfterEvidenceIndex: 0, Events.Count: 2 }
            && session.State is { StructuredInput: true, OfficialTimerActive: true, Dirty: false },
            "Structured sessions enter the event calculator directly with an owned initial batch");
        session.FeedEvent(Damage(3, Start + 1100)); Get(session.SnapshotAsync());
        check(requests[^1].Batch is { AfterEvidenceIndex: 2, Events.Count: 1 }
            && requests[^1].Batch.Events[0].Sequence == 3,
            "A normal append sends only the new event, without capturing the retained prefix");
        Get(session.SnapshotAsync(Start + 2500));
        check(requests[^1].Batch is { AfterEvidenceIndex: 3, Events.Count: 0 }
            && requests[^1].Observer is { TimestampMs: var stamp, ElapsedMs: var elapsed } && stamp == Start + 2500 && elapsed == 2500,
            "An observer refresh sends a numeric Unix clock and an empty event suffix");
        Get(session.SnapshotAsync()); var calculations = requests.Count; Get(session.SnapshotAsync());
        check(requests.Count == calculations, "Unchanged watermark reads return to the cached result without another event calculation");
        Complete(session.ReleaseCalculatorAsync()); session.FeedEvent(Damage(4, Start + 3100)); Get(session.SnapshotAsync());
        check(requests[^1].Batch is { AfterEvidenceIndex: 0, Events.Count: 4 },
            "Releasing a dormant calculator retains events and replays the prefix when new work is demanded");

        var data = Obj("""{"nested":{"value":7},"items":[{"value":8}]}""");
        var original = new TraceEvent(1, Start, "buff_start", data, Obj("""{"operation_seq":9}"""));
        EndfieldLogs.Core.Events.BattleEvent? captured = null;
        using var isolated = Session(() => (batch, _, _) => { captured = batch.Events.Single(); return Value(1); });
        isolated.FeedEvent(original);
        ((IDictionary<string, EvidenceValue>)((EvidenceObject)data.Get("nested")).Fields)["value"] = new EvidenceInteger(-1);
        ((IDictionary<string, EvidenceValue>)original.Source.Fields)["operation_seq"] = new EvidenceInteger(-1);
        Get(isolated.SnapshotAsync());
        using var opening = Session(() => (_, _, _) => Value(1));
        opening.FeedEvent(Event(1, Start, "atb", """{"owner":"chr_0001_test","reason":"SyncCurValue","value":200}"""));
        opening.FeedEvent(Event(2, Start, "battle_timer", """{"phase":"start","source":"PacketBattleState"}"""));
        opening.FeedEvent(Event(3, Start + 2500, "official_timer", """{"phase":"start","game_id":"stage"}"""));
        check(opening.HistoryEventContext().Count(e => e.Type == "atb") == 1,
            "Opening sync survives both timer starts exactly once");
        opening.FeedEvent(Damage(4, Start + 3000));
        opening.FeedEvent(Event(5, Start + 3100, "official_timer", """{"phase":"end","game_id":"stage"}"""));
        opening.FeedEvent(Event(6, Start + 3200, "atb", """{"reason":"SyncCurValue","value":75}"""));
        opening.FeedEvent(Event(7, Start + 4000, "battle_timer", """{"phase":"start"}"""));
        opening.FeedEvent(Event(8, Start + 4500, "official_timer", """{"phase":"start","game_id":"stage"}"""));
        check(!opening.HistoryEventContext().Any(e => e.Type is "damage" or "atb"),
            "Unrelated balances and damage cannot spill into the next fight");

        var frozen = isolated.HistoryEventContext().Single();
        check(captured is not null && ReferenceEquals(captured, frozen)
            && ((EvidenceObject)frozen.Data.Get("nested")).Get("value") is EvidenceInteger { Value: var saved } && saved == 7
            && frozen.Source.Get("operation_seq") is EvidenceInteger { Value: var operation } && operation == 9
            && ((IDictionary<string, EvidenceValue>)frozen.Data.Fields).IsReadOnly
            && ((IList<EvidenceValue>)((EvidenceArray)frozen.Data.Get("items")).Items).IsReadOnly,
            "New evidence is detached once, then immutable event objects are shared with calculator and history readers");
    }

    private static void ConcurrentAndReset(Action<bool, string> check)
    {
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        List<LiveEventBatch> requests = [];
        using (var session = Session(() => (batch, _, _) =>
        {
            requests.Add(batch); if (requests.Count == 1) { entered.Set(); Wait(release); }
            return Value(batch.AfterEvidenceIndex + batch.Events.Count);
        }))
        {
            session.FeedEvent(Damage(1, Start)); var first = session.SnapshotAsync(); Wait(entered);
            try
            {
                session.FeedEvent(Damage(2, Start + 100)); var next = session.SnapshotAsync(); release.Set();
                check(Count(Get(first)) == 1 && Count(Get(next)) == 2
                    && requests[1] is { AfterEvidenceIndex: 1, Events.Count: 1 }
                    && session.State is { SourceRevision: 2, Dirty: false },
                    "A queued event refresh captures its suffix after acquiring the calculator and publishes the newest watermark last");
            }
            finally { release.Set(); }
        }

        entered.Reset(); release.Reset(); var factories = 0;
        using var reset = Session(() =>
        {
            var identity = ++factories;
            return (_, _, _) => { if (identity == 1) { entered.Set(); Wait(release); } return Value(identity); };
        });
        reset.FeedEvent(Damage(1, Start)); var obsolete = reset.SnapshotAsync(); Wait(entered);
        try
        {
            reset.Reset(); reset.FeedEvent(Damage(2, Start + 100)); release.Set();
            check(Get(obsolete) is null && reset.State is { Dirty: true, DiscardedResults: 1 }
                && Count(Get(reset.SnapshotAsync())) == 2 && factories == 2,
                "Reset rejects an old event completion and starts the new generation with independent state");
        }
        finally { release.Set(); }
    }

    private static void FailureAndCancellation(Action<bool, string> check)
    {
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var factories = 0; List<(int Factory, LiveEventBatch Batch)> requests = [];
        using (var session = Session(() =>
        {
            var identity = ++factories;
            return (batch, _, _) =>
            {
                requests.Add((identity, batch));
                if (identity == 1 && batch.AfterEvidenceIndex > 0) { entered.Set(); Wait(release); throw new InvalidDataException("synthetic failure"); }
                return Value(batch.AfterEvidenceIndex + batch.Events.Count);
            };
        }))
        {
            session.FeedEvent(Damage(1, Start)); Get(session.SnapshotAsync());
            session.FeedEvent(Damage(2, Start + 100)); var failure = session.SnapshotAsync(); Wait(entered);
            try
            {
                session.FeedEvent(Damage(3, Start + 200)); release.Set();
                check(Count(Get(failure)) == 2 && session.State is { Dirty: true, SourceRevision: 2 }
                    && requests[^1] is { Factory: 2, Batch.AfterEvidenceIndex: 0, Batch.Events.Count: 2 },
                    "Independent fallback replays exactly the failed request prefix and excludes evidence arriving during that calculation");
                check(Count(Get(session.SnapshotAsync())) == 3 && factories == 2
                    && requests[^1] is { Factory: 2, Batch.AfterEvidenceIndex: 2, Batch.Events.Count: 1 },
                    "A successful fallback becomes the retained calculator for subsequent suffixes");
            }
            finally { release.Set(); }
        }

        entered.Reset(); release.Reset(); factories = 0; requests.Clear();
        using var cancel = Session(() =>
        {
            var identity = ++factories;
            return (batch, _, token) =>
            {
                requests.Add((identity, batch));
                if (identity == 1 && batch.AfterEvidenceIndex > 0) { entered.Set(); Wait(release); token.ThrowIfCancellationRequested(); }
                return Value(batch.AfterEvidenceIndex + batch.Events.Count);
            };
        });
        cancel.FeedEvent(Damage(1, Start)); Get(cancel.SnapshotAsync()); cancel.FeedEvent(Damage(2, Start + 100));
        using CancellationTokenSource request = new(); var pending = cancel.SnapshotAsync(cancellationToken: request.Token); Wait(entered);
        try
        {
            request.Cancel(); release.Set(); var canceled = false;
            try { Get(pending); } catch (OperationCanceledException) { canceled = true; }
            check(canceled && cancel.State.Dirty && Count(cancel.ReadSnapshot()) == 1
                && Count(Get(cancel.SnapshotAsync())) == 2 && factories == 2
                && requests[^1].Batch is { AfterEvidenceIndex: 0, Events.Count: 2 },
                "Cancellation preserves the publication and retained evidence but discards a potentially partial calculator before replay");
        }
        finally { release.Set(); }
    }

    private static void PublicationAndDemand(Action<bool, string> check)
    {
        using var publisher = new LiveSnapshotPublisher(Session(() => (batch, _, _) =>
            Value(batch.AfterEvidenceIndex + batch.Events.Count)), TimeSpan.Zero);
        check(Get(publisher.PublishPendingAsync()) is { Snapshot: null, SourceGeneration: 0 },
            "An event publisher begins with the same ordered clear envelope as a legacy publisher");
        publisher.FeedEvent(Damage(1, Start)); var first = Get(publisher.PublishPendingAsync())!;
        publisher.FeedEvent(Timer(2, Start + 100, "reset", official: false)); publisher.FeedEvent(Damage(3, Start + 200));
        var clear = Get(publisher.PublishPendingAsync())!; var next = Get(publisher.PublishPendingAsync())!;
        check(first.Snapshot is not null && clear is { Snapshot: null, SourceGeneration: 1, SourceRevision: 0 }
            && next.SourceGeneration == 1 && next.SourceRevision == 1 && Count(next.Snapshot) == 1
            && first.Sequence < clear.Sequence && clear.Sequence < next.Sequence,
            "A structured timer reset publishes its clear before any data in the replacement generation");
        publisher.FeedEvents([Damage(4, Start + 300), Timer(5, Start + 400, "reset", official: false),
            Damage(6, Start + 500), Damage(7, Start + 600)]);
        var batchClear = Get(publisher.PublishPendingAsync())!;
        var batchResult = Get(publisher.PublishPendingAsync())!;
        check(batchClear is { Snapshot: null, SourceGeneration: 2 } && batchResult.SourceGeneration == 2
            && batchResult.SourceRevision == 2 && Count(batchResult.Snapshot) == 2 && batchClear.Sequence < batchResult.Sequence,
            "A complete batch retains ordered reset publication and only the subsequent business evidence");

        var leave = Event(8, Start + 700, "battle_timer",
            """{"phase":"reset","source":"SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST"}""");
        var lobby = Event(9, Start + 800, "battle_timer",
            """{"phase":"reset","source":"CS_SCENE_LOAD_FINISH"}""");
        publisher.FeedEvents([leave, lobby, Event(10, Start + 900, "squad", "{}")]);
        var held = Get(publisher.PublishPendingAsync());
        check(Count(held?.Snapshot) == 2 && publisher.SessionState.HitCount == 0 &&
            Get(publisher.PublishPendingAsync()) == null, "Lobby context cannot replace the last completed damage summary");
        publisher.FeedEvent(Timer(11, Start + 1000, "start"));
        check(Get(publisher.PublishPendingAsync()) is { Snapshot: null }, "Next challenge releases the retained summary");
        publisher.FeedEvent(Damage(12, Start + 1100));
        check(Get(publisher.PublishPendingAsync())?.Snapshot != null && publisher.SessionState.HitCount == 1,
            "The new battle does not inherit the previous evidence");
        publisher.FeedEvent(leave);
        publisher.Reset();
        check(Get(publisher.PublishPendingAsync()) is { Snapshot: null }, "Capture reset always discards held summaries");

        publisher.FeedEvents([Damage(13, Start + 1200), Damage(14, Start + 1300), leave, lobby]);
        check(Count(Get(publisher.PublishPendingAsync())?.Snapshot) == 2 && publisher.SessionState.HitCount == 0,
            "A hit and departure in the same batch still publish final damage before releasing the session");

        var compactCalls = 0;
        using var streams = new LiveAnalysisStreams(() => Session(() => (batch, _, _) =>
        {
            compactCalls++;
            return Value(batch.AfterEvidenceIndex + batch.Events.Count);
        }), TimeSpan.Zero);
        using var compact = streams.Subscribe(); compact.TryRead(out _); Complete(streams.FlushPendingAsync());
        streams.FeedEvent(Damage(1, Start)); Complete(streams.FlushPendingAsync()); compact.TryRead(out var compactResult);
        check(Count(compactResult?.Snapshot) == 1 && compactCalls == 1,
            "A compact-only event subscriber performs no full-report work");
        using var late = streams.Subscribe();
        check(late.TryRead(out var cached) && Count(cached?.Snapshot) == 1 && compactCalls == 1,
            "Late observers receive the existing publication");
        late.Dispose();
        streams.FeedEvent(Damage(2, Start + 100)); Complete(streams.FlushPendingAsync()); compact.TryRead(out compactResult);
        check(Count(compactResult?.Snapshot) == 2 && compactCalls == 2,
            "Only one calculation per revision");
    }

    private static void ResourceRefresh(Action<bool, string> check)
    {
        using ManualResetEventSlim entered = new(), release = new();
        var ingested = 0;
        using var streams = new LiveAnalysisStreams(read => Session(() => (batch, _, _) =>
        {
            var mode = read();
            ingested += batch.Events.Count;
            if (mode is { IncludeReactionTrigger: false }) { entered.Set(); Wait(release); }
            return Value(batch.AfterEvidenceIndex + batch.Events.Count + (mode == null ? 0 : mode.IncludeSkillConverter ? 10 : 20));
        }), null, TimeSpan.Zero);
        using var sub = streams.Subscribe();
        sub.TryRead(out _);
        Complete(streams.FlushPendingAsync());
        streams.FeedEvents([Timer(1, Start, "start"), Damage(2, Start+200), Timer(3, Start+300, "end")]);
        Complete(streams.FlushPendingAsync());
        sub.TryRead(out var before);
        streams.SetResourceAttribution(new());
        Complete(streams.FlushPendingAsync());
        sub.TryRead(out var enabled);
        check(Count(before?.Snapshot)==3 && Count(enabled?.Snapshot)==13 && before!.StreamId==enabled!.StreamId
            && before.Sequence+1==enabled.Sequence && streams.State().ClosedByOfficialTimerEnd,
            "An idle overlay reprojects the closed battle immediately without a reset or another hit");
        streams.SetResourceAttribution(new(true,false));
        Complete(streams.FlushPendingAsync());
        sub.TryRead(out var adjusted);
        check(Count(adjusted?.Snapshot)==23,
            "Weight changes retain evidence in the same session");
        streams.SetResourceAttribution(new(false,false));
        var oldWork = streams.FlushPendingAsync();
        Wait(entered);
        streams.SetResourceAttribution(null);
        release.Set();
        Complete(oldWork);
        check(!sub.TryRead(out _), "A superseded attribution result is never published");
        Complete(streams.FlushPendingAsync());
        sub.TryRead(out var disabled);
        check(Count(disabled?.Snapshot)==3 && streams.State().HitCount==1,
            "Turning off the experiment restores the original result with no duplicate input");
        streams.SetResourceAttribution(null);
        Complete(streams.FlushPendingAsync());
        check(!sub.TryRead(out _), "Unchanged settings never restart the calculator");
        streams.SetResourceAttribution(new());
        Complete(streams.FlushPendingAsync());
        sub.TryRead(out var restored);
        check(Count(restored?.Snapshot) == 13 && restored!.Sequence > disabled!.Sequence
            && ingested == 3 && streams.State().DiscardedResults == 1,
            "Returning to either completed policy publishes a fresh sequence without replay or full calculation");
        streams.FeedEvent(Event(4, Start + 500, "battle_result", "{}"));
        streams.SetResourceAttribution(null);
        Complete(streams.FlushPendingAsync());
        sub.TryRead(out var changed);
        check(Count(changed?.Snapshot) == 4 && ingested == 4,
            "New evidence invalidates every cached policy even when a toggle precedes publication");
        streams.Reset();
        Complete(streams.FlushPendingAsync()); sub.TryRead(out _);
        streams.FeedEvent(Damage(1, Start + 1000));
        streams.SetResourceAttribution(new());
        Complete(streams.FlushPendingAsync());
        sub.TryRead(out var fresh);
        check(Count(fresh?.Snapshot) == 11 && ingested == 5,
            "Reset cannot leak the previous battle into a new policy selection");
        foreach (var percent in new[] { 25, 75, 25, 50 })
        {
            streams.SetResourceAttribution(new(AttackerPercent:percent));
            Complete(streams.FlushPendingAsync());
            sub.TryRead(out _);
        }
        check(ingested == 5, "Changing percentages never consumes prior events a second time");
    }

    private static void SharedEventOwnership(Action<bool, string> check)
    {
        IReadOnlyList<EndfieldLogs.Core.Events.BattleEvent> observed = [];
        using var streams = new LiveAnalysisStreams(() => Session(() => (batch, _, _) =>
        {
            observed = batch.Events;
            return Value(batch.AfterEvidenceIndex + batch.Events.Count);
        }), TimeSpan.Zero);
        using var compact = streams.Subscribe(); compact.TryRead(out _);
        var original = new TraceEvent(1, Start, "buff_start", Obj("""{"nested":{"value":7}}"""), Obj("""{"seq":1}"""));
        streams.FeedEvent(original);
        ((IDictionary<string, EvidenceValue>)((EvidenceObject)original.Data.Get("nested")).Fields)["value"] = new EvidenceInteger(-1);
        Complete(streams.FlushPendingAsync()); Complete(streams.FlushPendingAsync());
        check(observed.Count == 1
            && ((EvidenceObject)observed[0].Data.Get("nested")).Get("value") is EvidenceInteger { Value: var value } && value == 7,
            "Retained event evidence is isolated from caller mutations");

        var backing = new Dictionary<string, EvidenceValue> { ["value"] = new EvidenceInteger(8) };
        var pairs = new List<KeyValuePair<string, EvidenceValue>> { new("duplicate", new EvidenceInteger(1)), new("duplicate", new EvidenceInteger(2)) };
        var external = new EvidenceObject(new System.Collections.ObjectModel.ReadOnlyDictionary<string, EvidenceValue>(backing)) { SourcePairs = pairs };
        var batch = new List<TraceEvent> { new(2, Start + 100, "buff_start", external, Obj("{}")), Damage(3, Start + 200) };
        streams.FeedEvents(batch); backing["value"] = new EvidenceInteger(-1); pairs.Clear(); batch.Clear();
        Complete(streams.FlushPendingAsync());
        check(observed.Count == 2
            && observed[0].Sequence == 2 && observed[1].Sequence == 3
            && observed[0].Data.Get("value") is EvidenceInteger { Value: var saved } && saved == 8
            && observed[0].Data.SourcePairs is { Count: 2 },
            "Grouped input detaches arbitrary read-only wrappers, duplicate source pairs and the caller's list once before sharing ordered events");

        var trusted = observed[0];
        var attached = new List<KeyValuePair<string, EvidenceValue>> { new("later", new EvidenceInteger(9)) };
        var recaptured = LiveBattleSession.CaptureEvent(trusted with { Data = trusted.Data with { SourcePairs = attached } });
        attached.Clear();
        check(recaptured.Data.SourcePairs is { Count: 1 },
            "Reusing protected fields does not make newly attached mutable source-pair evidence trusted");

        var parsed = (TraceEvent)TraceJsonl.Parse(TraceJsonl.Serialize(original with { Sequence = 4 }), false);
        streams.FeedEvent(parsed); Complete(streams.FlushPendingAsync()); Complete(streams.FlushPendingAsync());
        check(ReferenceEquals(observed.Single(), parsed),
            "Parsed immutable events pass unchanged through the runtime session");
        var nested = (EvidenceObject)parsed.Data.Get("nested");
        var writable = (EvidenceObject)EvidenceJson.Clone(parsed.Data);
        ((IDictionary<string, EvidenceValue>)((EvidenceObject)writable.Get("nested")).Fields)["value"] = new EvidenceInteger(99);
        check(!ReferenceEquals(writable, parsed.Data) && nested.Get("value") is EvidenceInteger { Value: var unchanged } && unchanged == -1,
            "Public writable copies cannot alter a parsed event shared with runtime consumers");
    }

    private static void Production(Action<bool, string> check)
    {
        var directory = Directory.CreateTempSubdirectory("endfield-event-session-");
        try
        {
            SharedAllocations(new(directory.FullName), check);
            {
                ResourceFiles resources = new(directory.FullName);
                using var direct = LiveBattleSession.Create(resources, new(2026, 10, 29), timeZone: TimeZoneInfo.Utc);
                using var legacy = LiveBattleSession.Create(resources, new(2026, 10, 29), timeZone: TimeZoneInfo.Utc);
                var events = new[] { Timer(1, Start, "start"), Damage(2, Start + 100), Damage(3, Start + 1100) };
                foreach (var item in events)
                {
                    direct.FeedEvent(item);
                    legacy.FeedLines(item.Type == "damage" ? DamageLegacyExporter.Lines(item, 0) : TimerLegacyExporter.Lines(item, 0));
                }
                check(EvidenceJson.PythonEquals(Get(direct.SnapshotAsync())!, Get(legacy.SnapshotAsync())!)
                    && EvidenceJson.PythonEquals(Get(direct.SnapshotAsync(Start + 2100))!, Get(legacy.SnapshotAsync(1100))!),
                    "Production event sessions preserve legacy summary evidence and numeric observer timing across midnight");
                var end = Timer(4, Start + 3100, "end"); direct.FeedEvent(end); legacy.FeedLines(TimerLegacyExporter.Lines(end, 0));
                check(EvidenceJson.PythonEquals(Get(direct.SnapshotAsync())!, Get(legacy.SnapshotAsync())!)
                    && direct.State is { ClosedByOfficialTimerEnd: true, OfficialTimerActive: false },
                    "Official completion closes the structured battle using the same timing and evidence rules");
                var calculations = direct.State.Calculations;
                direct.FeedEvent(Event(5, Start + 4100, "clock_tick", """{"source":"GAME_CLOCK_TICK"}""")); Get(direct.SnapshotAsync());
                check(direct.State.Calculations == calculations,
                    "A heartbeat following official completion does not recalculate the closed structured battle");
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void SharedAllocations(ResourceFiles files, Action<bool, string> check)
    {
        LiveBattleEngine? engine = null;
        using var streams = new LiveAnalysisStreams(read => Session(() =>
        {
            engine = new(BattleIngestionResources.Load(files, true), BattleReportAnalysis.Load(files, TimeZoneInfo.Utc,
                retainResourceEvidence: true), new(2026, 10, 29), TimeZoneInfo.Utc, read);
            return engine.SummaryEvents;
        }), null, TimeSpan.Zero);
        using var common = streams.Subscribe();
        void Publish() => Complete(streams.FlushPendingAsync());
        EvidenceObject Snapshot() => streams.Current().Snapshot ?? throw new InvalidOperationException(streams.State().LastError);
        Publish();
        streams.FeedEvents([Timer(1, Start, "start"), Damage(2, Start + 100), Damage(3, Start + 1100)]);
        Publish();
        var original = Snapshot().Get("participants");
        check(engine?.Diagnostics is { ReportBuilds: 1, ResourceCalculations: 0 } &&
            Snapshot().Get("resource_participants") is EvidenceNull, "No experimental consumer means no resource pass");
        using var remote = streams.Subscribe(AttributionViews.Resource);
        Publish();
        var selected = Snapshot().Get("resource_participants");
        check(selected is EvidenceArray && EvidenceJson.PythonEquals(original, Snapshot().Get("participants")) &&
            engine!.Diagnostics is { ReportBuilds: 1, ResourceCalculations: 1, TraceReplays: 0 },
            "An experimental socket keeps ordinary totals and derives its own from the current ledger");
        streams.SetResourceAttribution(new());
        using var second = streams.Subscribe(AttributionViews.Resource);
        Publish(); remote.Dispose(); second.Dispose(); Publish();
        check(engine!.Diagnostics.ResourceCalculations == 1 && Snapshot().Get("resource_participants") is EvidenceArray,
            "Additional consumers share the same projection and leaving sockets do not cancel local demand");
        streams.SetResourceAttribution(null); Publish();
        check(Snapshot().Get("resource_participants") is EvidenceNull, "The last experimental consumer removes the alternate view");
        streams.SetResourceAttribution(new()); Publish();
        check(engine.Diagnostics is { ResourceCalculations: 1, ReportBuilds: 1, IngestedLines: 3, TraceReplays: 0 } &&
            EvidenceJson.PythonEquals(selected, Snapshot().Get("resource_participants")),
            "Toggling off and on reuses ordinary evidence and the most recent experimental totals");
        streams.SetResourceAttribution(null); Publish();
        streams.FeedEvent(Damage(4, Start + 1200)); Publish();
        check(engine.Diagnostics is { ResourceCalculations: 1, ReportBuilds: 2, IngestedLines: 4 },
            "Further hits only run ordinary allocation after the last consumer leaves");
        streams.SetResourceAttribution(new()); Publish();
        streams.SetResourceAttribution(new(AttackerPercent: 25)); Publish();
        check(engine.Diagnostics is { ResourceCalculations: 3, ReportBuilds: 2, IngestedLines: 4, TraceReplays: 0 }, "New evidence and actual rule changes invalidate the projection, never the ordinary report");
        var views = AttributionViews.Resource | AttributionViews.Support | AttributionViews.Combined;
        streams.SetResourceAttribution(new(AttackerPercent: 25) { Views = views }); Publish();
        check(Snapshot().Get("resource_participants") is EvidenceArray && Snapshot().Get("support_participants") is EvidenceArray
            && Snapshot().Get("combined_participants") is EvidenceArray
            && engine.Diagnostics is { ResourceCalculations: 5, ReportBuilds: 2, TraceReplays: 0 },
            "Three experimental views share one ordinary report and reuse the existing resource projection");
        streams.SetResourceAttribution(new(AttackerPercent: 25, DirectPercent: 75) { Views = views }); Publish();
        check(engine.Diagnostics is { ResourceCalculations: 7, ReportBuilds: 2, TraceReplays: 0 },
            "Changing amplification shares invalidates only the two affected views");
        var all = AttributionView.Alternatives.Aggregate((a,b) => a | b);
        streams.SetResourceAttribution(new(AttackerPercent: 25, DirectPercent: 75) { Views = all }); Publish();
        check(AttributionView.Alternatives.All(view => Snapshot().Get(view.Participants()) is EvidenceArray) &&
            engine.Diagnostics is { ResourceCalculations: 11, ReportBuilds: 2, TraceReplays: 0 },
            "Four self-buff combinations add only the missing policies to the same live report");
        streams.FeedEvent(Timer(5, Start + 3100, "end")); Publish();
        var closed = engine.Diagnostics;
        for (var i = 0; i < 10; ++i)
            streams.FeedEvent(Event(6 + i, Start + 4100 + i * 1000, "clock_tick", """{"source":"GAME_CLOCK_TICK"}"""));
        streams.SetResourceAttribution(null); Publish();
        streams.SetResourceAttribution(new(AttackerPercent: 25)); Publish();
        check(engine.Diagnostics.ReportBuilds == closed.ReportBuilds &&
            engine.Diagnostics.ResourceCalculations == closed.ResourceCalculations &&
            engine.Diagnostics.IngestedLines == closed.IngestedLines && streams.State().LineCount == 15 &&
            Snapshot().Get("resource_participants") is EvidenceArray,
            "Post-battle ticks retain their evidence indices without invalidating the cached view on toggle");
        streams.FeedEvent(Timer(16, Start + 15000, "end", official: false)); Publish();
        check(engine.Diagnostics is { IngestedLines: 16, TraceReplays: 0 },
            "A later packet consumes the deferred ticks in their original positions exactly once");
        streams.FeedEvents([Timer(17, Start + 16000, "start"), Damage(18, Start + 16100)]); Publish();
        check(streams.State() is { HitCount: 1, OfficialTimerActive: true } &&
            engine.Diagnostics is { ReportBuilds: 1, ResourceCalculations: 1, IngestedLines: 2 },
            "The next timer starts independent ordinary evidence and experimental totals");
        var held = Snapshot().Get("participants");
        TraceEvent Leave(int sequence) => Event(sequence, Start + 16200 + sequence, "battle_timer",
            """{"phase":"reset","source":"CS_SCENE_LOAD_FINISH"}""");
        streams.FeedEvent(Leave(19)); Publish();
        streams.SetResourceAttribution(new() { Views = AttributionViews.Self });
        streams.FeedEvent(Event(20, Start + 16220, "clock_tick", """{"source":"GAME_CLOCK_TICK"}"""));
        Publish();
        check(Snapshot().Get(AttributionViews.Self.Participants()) is EvidenceArray &&
            EvidenceJson.PythonEquals(held, Snapshot().Get("participants")) && streams.State().HitCount == 0,
            "The held battle supports a previously undemanded self-buff view while lobby packets arrive");
        streams.FeedEvent(Leave(21)); Publish();
        streams.SetResourceAttribution(null); Publish();
        check(Snapshot().Get(AttributionViews.Self.Participants()) is EvidenceNull &&
            EvidenceJson.PythonEquals(held, Snapshot().Get("participants")), "Returning to ordinary after a second scene change retains the result");
        streams.SetResourceAttribution(new(AttackerPercent: 75) { Views = all }); Publish();
        check(AttributionView.Alternatives.All(view => Snapshot().Get(view.Participants()) is EvidenceArray) &&
            engine.Diagnostics is { ReportBuilds: 1, TraceReplays: 0 }, "A held ledger supplies every overlay without another report or replay");
        streams.Reset(); Publish();
        check(streams.Current().Snapshot == null, "A capture reset releases the last battle and its views");
    }
}
