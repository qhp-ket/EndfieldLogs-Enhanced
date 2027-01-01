using System.Text;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Tracing;

internal static partial class TraceEventHistorySpecs
{
    private static void IndexedSelections(Action<bool, string> check, string root)
    {
        var first = Path.Combine(root, "trace_one.jsonl");
        var second = Path.Combine(root, "trace_two.jsonl");
        TraceHeader header = new("indexed", 1, null, "csharp", "test", "UTC", 0, new Dictionary<string, string>());
        var source = Obj("""{"session_id":"same","operation_seq":42}""");
        var seq = 0;
        var stamp = new DateTimeOffset(2026, 12, 31, 23, 58, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        void Battle(TraceJsonlWriter writer, int number)
        {
            var at = stamp + number * 60_000;
            void Write(TraceEvent item) => writer.Write(item with { Source = source, ClientTickMs = 123 });
            Write(Event(++seq, at - 10, "entity_stats", """{"entity_id":"10","kind":"enemy","template":"eny_0001_test","attributes":[{"attr_type":4,"value":200}]}"""));
            Write(Event(++seq, at, "official_timer", """{"phase":"start","source":"test","game_id":"stage","challenge_start_ts":1}"""));
            Write(Damage(++seq, at + 1));
            Write(Event(++seq, at + 2, "battle_timer", """{"phase":"end","source":"PacketBattleState","sane":true,"elapsed_ms":2,"official":true}"""));
            Write(Damage(++seq, at + 3));
            Write(Event(++seq, at + 4, "clock_tick", """{"source":"CS_BATTLE_OP","tick_ms":123}"""));
            Write(Event(++seq, at + 4, "official_timer", """{"phase":"end","source":"test","game_id":"stage","pass_time":4,"is_pass":true}"""));
        }
        using (TraceJsonlWriter writer = new(File.Create(first), header)) Battle(writer, 0);
        using (TraceJsonlWriter writer = new(File.Create(second), header with { Volume = 2, PreviousVolume = new(1, Path.GetFileName(first)) }))
        {
            Battle(writer, 1);
            Battle(writer, 2);
            writer.Write(Event(++seq, stamp + 175_000, "future_observation", "{\"payload\":\"" + new string('x', 140_000) + "\"}"));
            Battle(writer, 3);
        }

        var records = new HistoryCatalog().Read(first, true);
        var chain = records[0].StructuredSource!;
        var last = records[^1];
        var resume = new TraceScan(chain, last.SourceStartLine);
        check(records.Count == 4 && resume.FirstVolume == 1 && resume.StartOrdinal > records[1].SourceEndLine &&
            resume.FirstSequence == resume.StartOrdinal, "Restart recovers the clock preceding an official end in the second volume");
        var unverified = new TraceVolumeChain(chain.Volumes, []);
        check(new TraceScan(unverified, last.SourceStartLine).StartOrdinal == 0, "Metadata alone never authorizes skipping event bodies");
        using (StructuredSelection sequential = new(records[0] with { StructuredSource = unverified }, default))
        {
            foreach (var record in records)
            {
                var full = sequential.Next(record with { StructuredSource = unverified });
                var selected = HistorySelection.Read(record);
                check(selected.Events.Count(item => item.Type == "damage") == 2 &&
                    selected.Events.Any(item => item.Type == "entity_stats") &&
                    selected.Events.Select(TraceJsonl.Serialize).SequenceEqual(full.Events.Select(TraceJsonl.Serialize)),
                    "Sparse and shared forward reads preserve exact context, timer, definitions and only selected damage");
            }
            sequential.Verify();
        }
        using (var cancel = new CancellationTokenSource())
        using (StructuredSelection selection = new(records[0], cancel.Token))
        {
            selection.Next(records[0]);
            cancel.Cancel();
            try { selection.Verify(); throw new InvalidOperationException("Canceled validation published results"); }
            catch (OperationCanceledException) { check(true, "Cancellation also applies during skipped-tail validation"); }
        }

        var codec = new SettingsCodec(new SettingsContext(root));
        var files = new ResourceFiles(root);
        var index = new HistoryIndex(Path.Combine(root, "cache"), resources: files);
        using HistoryController controller = new(new SettingsStore(codec.Load(), codec), index, new HistoryAnalyzer(files, TimeZoneInfo.Utc));
        void Finish(Task pending)
        {
            pending.GetAwaiter().GetResult();
            var errors = controller.Drain().SelectMany(note => note.Errors).ToArray();
            if (errors.Length > 0) throw new InvalidDataException(string.Join(", ", errors));
        }
        Finish(controller.ImportFilesAsync([first]));
        var newestFirst = controller.Records.Select(row => row.Key).ToArray();
        var oldTime = File.GetLastWriteTimeUtc(second);
        var bytes = File.ReadAllBytes(second);
        var needle = bytes.AsSpan().IndexOf("xxxxxxxxxxxxxxxx"u8) + 90_000;
        bytes[needle] = (byte)'y';
        File.WriteAllBytes(second, bytes);
        File.SetLastWriteTimeUtc(second, oldTime);
        controller.LoadAsync(newestFirst.TakeLast(2)).GetAwaiter().GetResult();
        check(controller.Drain().SelectMany(n => n.Errors).Count() == 2 && controller.DisplayedKey == null &&
            !Directory.EnumerateFiles(root, "*.report*", SearchOption.AllDirectories).Any(),
            "A changed tail with identical length and timestamps invalidates all staged results and deletes temporary files");
        bytes[needle] = (byte)'x';
        File.WriteAllBytes(second, bytes);
        File.SetLastWriteTimeUtc(second, oldTime);
        Finish(controller.LoadAsync([newestFirst[1]]));
        Finish(controller.LoadAsync(newestFirst, openDetails: true));
        check(controller.DisplayedKey == newestFirst[^1] && controller.ReadOnlySnapshot() != null && controller.SummaryCacheHits == 1 &&
            controller.Records.All(row => row.AnalysisLoaded && row.TotalDamage == 200),
            "Unsorted mixed cache hits and misses share a scan without changing display order or details");
    }
}
