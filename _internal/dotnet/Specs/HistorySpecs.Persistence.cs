using System.IO.Compression;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;

internal static partial class HistorySpecs
{
    private static void PersistentReports(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("endfield-reports-");
        try
        {
            var root = folder.FullName;
            var trace = Path.Combine(root, "trace_20261225.log");
            var cache = Path.Combine(root, "index");
            var reports = Path.Combine(cache, "reports");
            File.WriteAllText(trace, Hit + "\n" + Hit.Replace("00:00:01", "00:01:01").Replace("hit=100", "hit=200") + "\n");
            HistoryController Reopen(bool experimental = false)
            {
                var context = new SettingsContext(root);
                var store = new SettingsStore(new() { Service = ServiceSettings.Default(context), ImportedTraceFiles = [trace] }, new(context));
                var controller = new HistoryController(store, new(cache, new(TimeZoneInfo.Utc)),
                    new HistoryAnalyzer(new(root), TimeZoneInfo.Utc, experimental));
                Wait(controller.RefreshAsync());
                if (controller.Drain().Any(n => n.Errors.Count != 0)) throw new InvalidOperationException("Could not list records");
                return controller;
            }
            void Load(HistoryController controller, string key, bool details = false)
            {
                Wait(controller.LoadAsync([key], details));
                if (controller.Drain().Single().Errors.Count != 0) throw new InvalidOperationException("Could not load record");
            }
            string first, second, original;
            EvidenceObject report;
            using (var cold = Reopen())
            {
                first = cold.Records[0].Key;
                second = cold.Records[1].Key;
                Load(cold, first);
                report = cold.ReadOnlySnapshot()!;
                original = Directory.GetFiles(reports, "*.report").Single();
                Load(cold, second);
                check(cold.DiskCacheHits == 0 && Total(report) == 200, "First analysis stores completed results by battle");
            }
            using (var warm = Reopen())
            {
                check(warm.Records.All(r => r.AnalysisLoaded) && warm.Records.Select(r => r.TotalDamage).SequenceEqual([200d, 100d])
                    && warm.DisplayedKey is null, "Restart restores list statistics without switching to historical mode");
                Load(warm, first);
                check(warm.DiskCacheHits == 1 && Total(warm.ReadSummarySnapshot()) == 200 && warm.ReadOnlySnapshot() is null,
                    "A restarted overlay reads only the compact entry");
                Load(warm, first, true);
                check(warm.DiskCacheHits == 2 && EvidenceJson.PythonEquals(report, warm.ReadOnlySnapshot()!),
                    "The full entry restores the timeline and attribution");
                Load(warm, second);
                Load(warm, first);
                check(warm.DiskCacheHits == 3 && warm.SummaryCacheHits == 1, "Memory summaries take precedence over disk");
            }
            using (var other = Reopen(true))
            {
                Load(other, first);
                check(other.DiskCacheHits == 0, "Experimental attribution cannot reuse standard reports");
            }
            File.WriteAllText(original, "truncated");
            using (var damaged = Reopen())
            {
                check(!damaged.Records[0].AnalysisLoaded && damaged.Records[1].AnalysisLoaded && !File.Exists(original),
                    "A corrupt archive invalidates only its own battle and profile");
                Load(damaged, first, true);
                check(damaged.DiskCacheHits == 0 && Total(damaged.ReadOnlySnapshot()) == 200 && File.Exists(original),
                    "Rebuild a corrupt report from source");
            }
            using (var other = Reopen(true))
            {
                Load(other, first, true);
                check(other.DiskCacheHits == 1, "Experimental report survives corruption of the standard report");
            }
            using (var archive = ZipFile.Open(original, ZipArchiveMode.Update))
                archive.Entries.Single(entry => entry.Name == "report.json").Comment = "invalid digest";
            using (var damaged = Reopen())
            {
                Load(damaged, first);
                Load(damaged, first, true);
                check(damaged.DiskCacheHits == 1 && EvidenceJson.PythonEquals(report, damaged.ReadOnlySnapshot()!),
                    "A valid summary cannot mask a failed timeline checksum");
            }
            File.AppendAllText(trace, "\n");
            using (var changed = Reopen())
            {
                Load(changed, first);
                check(changed.DiskCacheHits == 0, "A changed file signature invalidates the same battle key after restart");
            }
            Directory.CreateDirectory(Path.Combine(root, "data"));
            File.WriteAllText(Path.Combine(root, "data", "resource-manifest.json"), "{}");
            using (var changed = Reopen())
            {
                Load(changed, first);
                check(changed.DiskCacheHits == 0, "Changed analysis resources invalidate persisted results");
            }
            for (var i = 0; i < 128; i++)
            {
                var path = Path.Combine(reports, i.ToString("x64") + ".report");
                File.WriteAllText(path, "");
                File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch.AddMinutes(i));
            }
            using (var limited = Reopen(true))
            {
                Load(limited, first);
                check(Directory.GetFiles(reports, "*.report").Length == 128 &&
                    !File.Exists(Path.Combine(reports, new string('0', 64) + ".report")), "Trim least recently used entries first");
            }
            Directory.Delete(reports, recursive: true);
            File.WriteAllText(reports, "blocked");
            using var blocked = Reopen();
            Load(blocked, first);
            check(Total(blocked.ReadSummarySnapshot()) == 200 && File.ReadAllText(reports) == "blocked",
                "Unwritable cache storage never blocks successful analysis");
        }
        finally { folder.Delete(recursive: true); }
    }
}
