using EndfieldLogs.Runtime.Updates;
using static EndfieldLogs.Runtime.Updates.Fixtures;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

using var signer = PublisherKeys.Key;
foreach (var scenario in new[] { "full", "delta", "conflict", "tamper-zip", "tamper-stage", "wrong-deletion",
                                  "failed-apply", "failed-start", "interrupted-rollback" })
{
    var temp = Directory.CreateTempSubdirectory("update-test-");
    try
    {
        await Exercise(temp.FullName, scenario);
        Console.WriteLine($"PASS {scenario}");
    }
    finally { temp.Delete(recursive: true); }
}

static async Task Exercise(string root, string scenario)
{
    var install = Directory.CreateDirectory(Path.Combine(root, "中文 便携版")).FullName;
    var original = Release(root, Start);
    var target = Release(root, End);
    var zip = Package(root, original, target, scenario != "full", scenario == "wrong-deletion");
    var expected = new Dictionary<string, byte[]>(original)
    {
        [".dev-gui/settings.json"] = "{\"user\":1}"u8.ToArray(),
        [".dev-gui/settings.json.bak"] = "{\"user\":2}"u8.ToArray(),
        [".dev-gui/logs/combat.jsonl"] = "combat"u8.ToArray(),
        [".dev-gui/logs/input.jsonl"] = "input"u8.ToArray(),
        [".dev-gui/history-index/data"] = "index"u8.ToArray(),
        ["notes.txt"] = "keep me"u8.ToArray(),
        ["_internal/data/custom.bin"] = [0, 1, 255]
    };
    if (scenario == "conflict") expected[Added] = "owned by user"u8.ToArray();
    foreach (var (name, data) in expected)
    {
        var path = Path.Combine(install, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
    }
    if (scenario == "tamper-zip")
    {
        var bytes = File.ReadAllBytes(zip);
        bytes[0] ^= 1;
        File.WriteAllBytes(zip, bytes);
    }

    Task<UpdateJob> Prepare() => UpdateDownload.PrepareAsync(install, Start, null, zip, new Progress<DownloadStatus>(), default);
    if (scenario is "tamper-zip" or "conflict" or "wrong-deletion")
    {
        try
        {
            await Prepare();
            throw new Exception($"Unexpected acceptance: {scenario}");
        }
        catch (InvalidDataException) { }
    }
    else
    {
        var job = await Prepare();
        if (scenario == "full")
        {
            job.Schedule();
            Require(UpdateJob.Scheduled(install)?.Id == job.Id && !File.Exists(job.Active), "Queued job did not persist");
            try { UpdateJob.Create(install); throw new Exception("Replaced an existing queued update"); }
            catch (InvalidDataException) { }
            job.Unschedule();
            File.WriteAllText(job.Installed(Work + "/pending"), "../invalid");
            try { UpdateJob.Scheduled(install); throw new Exception("Invalid job identifier accepted"); }
            catch (InvalidDataException) { }
            Require(UpdateJob.Scheduled(install) == null, "Invalid identifier blocked future updates");
            var quarantined = Directory.GetFiles(job.Installed(Work), "pending.invalid-*").Single();
            Require(File.ReadAllText(quarantined) == "../invalid", "Damaged marker was not quarantined");
            File.Delete(quarantined);
            job.Schedule();
            job.Unschedule();
        }
        var plan = job.Reload();
        Require(!File.Exists(job.At("stage/" + Unchanged)), "Unchanged runtime was staged");
        if (scenario == "tamper-stage")
        {
            File.AppendAllText(job.At("stage/" + App), "changed");
            try { plan.Apply(); throw new Exception("Tampered staging accepted"); }
            catch (InvalidDataException) { }
            Require(!File.Exists(job.Active), "Started modifying the installation before verification");
        }
        else if (scenario == "failed-apply")
        {
            // Windows permits staging verification but denies the rename after backup.
            using (File.OpenRead(job.At("stage/" + App)))
            {
                try { plan.Apply(); throw new Exception("Expected a sharing violation during replacement"); }
                catch (IOException) { }
            }
            Require(File.Exists(job.Active) && File.Exists(job.At("backup/" + App)) &&
                !File.Exists(job.Installed(App)), "The failure did not occur during replacement");
            job.Reload().Rollback();
        }
        else
        {
            plan.Apply();
            Require(File.Exists(job.Active), "Missing pending transaction");
            var upgraded = new Dictionary<string, byte[]>(expected);
            upgraded.Remove(Removed);
            foreach (var (name, data) in target) upgraded[name] = data;
            VerifyFiles(install, upgraded);
            if (scenario is "full" or "delta")
            {
                plan.Finish();
                expected = upgraded;
            }
            else
            {
                if (scenario == "interrupted-rollback")
                {
                    // The removed file is restored first. Deny access to a later backup, then
                    // retry from the persisted job, just as Recover.exe does after an interruption.
                    using var held = File.Open(job.At("backup/" + App), FileMode.Open, FileAccess.Read, FileShare.None);
                    try { plan.Rollback(); throw new Exception("Expected a backup sharing violation"); }
                    catch (IOException) { }
                    Require(File.Exists(job.Active) && File.Exists(job.Installed(Removed)) &&
                        File.Exists(job.At("backup/" + App)), "Rollback did not stop part-way");
                }
                var reopened = new UpdateJob(install, job.Id);
                reopened.Reload().Rollback();
            }
        }
        job.Clean();
    }
    VerifyFiles(install, expected);
    var work = Path.Combine(install, Work);
    Require(!Directory.Exists(work) || !Directory.EnumerateFileSystemEntries(work).Any(), "Transaction residue");
}

static void VerifyFiles(string root, Dictionary<string, byte[]> expected)
{
    var actual = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
        .Where(file => !file.StartsWith(Work + "/", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
    Require(actual.SetEquals(expected.Keys), "Unexpected installed file list");
    foreach (var (name, bytes) in expected)
        Require(File.ReadAllBytes(Path.Combine(root, name)).SequenceEqual(bytes), $"Content changed: {name}");
}
