using System.Text.Json.Nodes;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Models;
using EndfieldLogs.Core.Events;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Capture;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Tracing;

internal static class RecordingStateSpecs
{
    public static void Run(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("endfield-recording-state-");
        try
        {
            var fixture = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Specs/Fixtures/trace-bridge.json"));
            var sample = JsonNode.Parse(File.ReadAllBytes(fixture))!.AsArray().Single(row => row!["name"]!.GetValue<string>() == "0328-mixed-event-order")!;
            var steps = JsonNode.Parse(sample["config_json"]!.GetValue<string>())!["steps"]!.AsArray();
            var stamp = new DateTimeOffset(2026, 11, 5, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            TraceHeader header = new("live", 1, null, "csharp", "test", "UTC", 0, new Dictionary<string, string>());
            List<BattleEvent> live = [];
            CaptureArtifacts? destination = null;
            using var producer = TraceRecording.CreateLive(batch => { live.AddRange(batch); destination?.WriteTraceEvents(batch); }, header);
            using var artifacts = new CaptureArtifacts(producer, "missing.exe", folder.FullName);
            destination = artifacts;
            producer.BusinessObserved = artifacts.WriteEvent;
            void Emit(EvidenceObject row, long time)
            {
                var value = new BattleLogEvent("synthetic", stamp + time, TraceData.Text(row.Get("type")),
                    row.Fields.Where(pair => pair.Key is not ("type" or "timestamp_ms" or "session_id"))
                        .ToDictionary(pair => pair.Key, pair => (object?)pair.Value));
                producer.Handle(value);
            }
            foreach (var step in steps.Take(2)) Emit((EvidenceObject)EvidenceJson.Parse(step!["event_json"]!.GetValue<string>()), 0);
            var hit = JsonNode.Parse(steps[6]!["event_json"]!.GetValue<string>())!;
            hit["action"]!["damage_action"]!["details"]![0]!["value"] = -123.5;
            hit["action"]!["damage_action"]!["details"]![0]!["cur_hp"] = 10000;
            EvidenceObject Hit() => (EvidenceObject)EvidenceJson.Parse(hit.ToJsonString());
            Emit(Hit(), 1000);
            check(!artifacts.Recording && artifacts.EventFilePath is null && !Directory.EnumerateFiles(folder.FullName, "*", SearchOption.AllDirectories).Any(),
                "Capture can analyze damage before recording without creating session or trace files");
            check(live.Any(item => item.IsDamage) && live.All(item => item is not TraceEvent && ReferenceEquals(item, item.Capture())),
                "Unrecorded capture delivers immutable native events without creating file-format records");
            var first = artifacts.SetRecording(true)!;
            var original = artifacts.SetRecording(true);
            check(original == first, "Repeated start requests keep the current file group");
            Emit(Hit(), 2000);
            Emit(TraceData.Make(("type", "BattleOpAddBuff"), ("buff_inst_id", 999), ("str_id", "buff_pending"), ("src_inst_id", 11), ("target_inst_id", 333)), 2001);
            artifacts.SetRecording(false);
            var firstChain = TraceVolumes.Resolve(first.TracePath);
            var events = TraceVolumes.ReadEvents(firstChain).ToArray();
            check(!artifacts.Recording && !artifacts.IsWriting(first.TracePath) && !artifacts.IsWriting(first.SessionPath)
                && artifacts.SetRecording(false) is null, "Stop closes both files and is idempotent");
            check(events.Count(row => row.Type == "damage") == 1 && events.Any(row => row.Type == "buff_apply"),
                "Stopping flushes pending BUFF evidence and excludes hits observed before recording");
            var native = live.Last(item => item.IsDamage);
            var written = events.Single(item => item.IsDamage);
            check(TraceJsonl.Serialize(TraceModel.Encode(native) with { Sequence = written.Sequence }) == TraceJsonl.Serialize(written),
                "The queued encoder preserves the native hit, changing only its file sequence");
            var saved = File.ReadAllBytes(first.TracePath); var rawSaved = File.ReadAllBytes(first.SessionPath);
            Emit(Hit(), 3000);
            // A business call may carry both damage and BUFF creation. Only its BUFF context may seed a later recording.
            hit["action"]!["create_buff_action"] = JsonNode.Parse("""{"details":[{"buff_inst_id":1000,"str_id":"buff_seed","src_inst_id":11,"target_inst_id":333}]}""");
            Emit(Hit(), 3001);
            check(saved.SequenceEqual(File.ReadAllBytes(first.TracePath)) && rawSaved.SequenceEqual(File.ReadAllBytes(first.SessionPath)),
                "Capture continues while stopped without modifying the closed file group");
            var next = artifacts.SetRecording(true)!;
            hit["action"]!.AsObject().Remove("create_buff_action");
            Emit(Hit(), 4000);
            artifacts.SetRecording(false);
            var nextChain = TraceVolumes.Resolve(next.TracePath);
            var nextEvents = TraceVolumes.ReadEvents(nextChain).ToArray();
            check(first.TracePath != next.TracePath && first.SessionPath != next.SessionPath && nextChain.IsComplete
                && nextChain.Volumes.Count == 1 && nextChain.Volumes[0].Header.Volume == 1
                && firstChain.Volumes[0].Header.RecordingId != nextChain.Volumes[0].Header.RecordingId,
                "Every restart creates an independent first-volume trace and session with new recording identity");
            check(nextEvents.Count(row => row.Type == "damage") == 1 && live.Count(row => row.Type == "damage") == 4,
                "New recording contains only its new hit while the unchanged live producer retains all four hits");
            check(nextEvents.Select(row => row.Sequence).SequenceEqual(Enumerable.Range(1, nextEvents.Length).Select(value => (long)value)),
                "File event sequences restart continuously even when live evidence has advanced");
            var recording = artifacts.SetRecording(true)!;
            var context = new SettingsContext(folder.FullName);
            var settings = new SettingsStore(new() { Service = ServiceSettings.Default(context) }, new(context));
            var index = new HistoryIndex(Path.Combine(folder.FullName, "history"));
            var analyzer = new HistoryAnalyzer(new(folder.FullName), TimeZoneInfo.Utc, retainResourceEvidence: true);
            using var history = new HistoryController(settings, index, analyzer, artifacts.IsWriting);
            void Timer(string phase, long time) => Emit(TraceData.Make(("type", "SC_GAME_MECHANICS_SYNC_CHALLENGE_" + phase),
                ("game_id", "training"), ("challenge_start_ts", time)), time);
            Timer("START", 5000);
            Emit(Hit(), 5100);
            Emit(TraceData.Make(("type", "BattleOpModifyBattleState"), ("is_in_battle", false)), 5150);
            check(artifacts.CompletedBattle == null, "A combat phase exit inside a challenge cannot publish a partial row");
            Timer("COMPLETE", 5200);
            var end = artifacts.CompletedBattle;
            using (var trace = File.Open(recording.TracePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(trace))
                check(trace.Length > 0 && reader.ReadToEnd().Contains("\"damage\""),
                    "The open trace contains damage before stop, independently of the directory listing");
            Timer("START", 5300);
            Emit(Hit(), 5400);
            history.FollowRecordingAsync(end).GetAwaiter().GetResult();
            check(history.Drain().Single().Errors.Count == 0 && history.Records.Count == 1 &&
                history.Records[0].TotalDamage == 123.5 && artifacts.Recording,
                "A completed battle is listed before stopping, even when a new battle has already started");
            var firstRow = history.Records.Single();
            history.Select([firstRow.Key]);
            history.LoadAsync([firstRow.Key]).GetAwaiter().GetResult();
            check(history.Drain().Single().Errors.Count == 0 && history.ReadSummarySnapshot() != null &&
                HistorySelection.Read(firstRow).Events.Count(item => item.Type == "damage") == 1,
                "A recording can grow without invalidating the verified selected battle");
            history.LoadAsync([firstRow.Key], true).GetAwaiter().GetResult();
            check(history.Drain().Single().Errors.Count == 0 && history.SummaryCacheHits == 1 && history.ReadOnlySnapshot() != null,
                "Reopening details during recording reuses the committed result");
            Timer("COMPLETE", 5500);
            history.FollowRecordingAsync(artifacts.CompletedBattle).GetAwaiter().GetResult();
            history.Drain();
            history.ReleaseCache();
            history.LoadAsync([firstRow.Key], true).GetAwaiter().GetResult();
            check(history.Drain().Single().Errors.Count == 0 && history.DiskCacheHits == 1 && history.ReadOnlySnapshot() != null,
                "A later completed battle does not invalidate the first battle on disk");
            artifacts.SetRecording(false);
            var closedRows = new HistoryCatalog().Read(recording.SessionPath, false);
            check(index.Reports.Read(closedRows[0], analyzer.Profile, details: true) != null,
                "The completed recording reuses analysis saved while its writer was active");
            check(HistorySummaryCache.SameSource(firstRow, closedRows[0]) &&
                !HistorySummaryCache.SameSource(firstRow, closedRows[0] with { SourcePrefixSha256 = new string('0', 64) }),
                "A sealed session uses the same cache identity unless its battle prefix changed");
            check(history.Records.Count == 2 && history.SelectedRecords.Single().Key == firstRow.Key &&
                history.Records.Reverse().Select(row => (row.Key,row.SourcePrefixSha256)).SequenceEqual(
                    closedRows.Select(row => (row.Key,row.SourcePrefixSha256))),
                "Following a second completion preserves selection, identity and the normal replay digests");
            var normal = artifacts.SetRecording(true)!;
            Emit(Hit(), 6000);
            Emit(TraceData.Make(("type", "BattleOpModifyBattleState"), ("is_in_battle", false)), 6100);
            history.FollowRecordingAsync(artifacts.CompletedBattle).GetAwaiter().GetResult();
            history.Drain();
            var completed = history.Records.Single(row => row.FilePath == normal.SessionPath);
            Emit(TraceData.Make(("type", "BattleOpModifyBattleState"), ("is_in_battle", true)), 6200);
            Emit(Hit(), 6300);
            artifacts.SetRecording(false);
            check(HistorySummaryCache.SameSource(completed, new HistoryCatalog().Read(normal.SessionPath, false)[0]),
                "Ordinary combat exit seals the same prefix before and after the next fight");
            var invalid = artifacts.SetRecording(true)!;
            var priorHits = live.Count(item => item.IsDamage);
            artifacts.WriteTraceEvents([new TraceEvent(1, stamp, "damage", TraceData.Make(("bad", double.NaN)), TraceData.Make())]);
            Timer("COMPLETE", 6400);
            Emit(Hit(), 6500);
            check(!artifacts.Recording && artifacts.WriteErrors == 1 && artifacts.RecordingError != null &&
                artifacts.CompletedBattle == null && live.Count(item => item.IsDamage) == priorHits + 1,
                "A rejected queued write stops only the file pair and cannot seal a partial battle");
            var resumed = artifacts.SetRecording(true)!;
            for (int i = 0; i < 300; i++) Emit(Hit(), 7000 + i);
            var moved = artifacts.RotateRecording();
            Emit(Hit(), 7500);
            artifacts.SetRecording(false);
            var savedHits = TraceVolumes.ReadEvents(TraceVolumes.Resolve(moved.TracePath)).Where(item => item.IsDamage).ToArray();
            check(artifacts.RecordingError == null && savedHits.Length == 301 &&
                savedHits.Select(item => item.CapturedAtMs).SequenceEqual(Enumerable.Range(7000, 300).Append(7500).Select(ms => stamp + ms)),
                "A fresh recording drains bursts in order across rotation and stop");
            foreach (var path in new[] { invalid.TracePath, invalid.SessionPath, resumed.TracePath, resumed.SessionPath, first.TracePath, first.SessionPath, next.TracePath, next.SessionPath })
            {
                using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                check(exclusive.Length > 0, "Stopped files release their handles before returning");
            }
        }
        finally { Directory.Delete(folder.FullName, true); }
    }
}
