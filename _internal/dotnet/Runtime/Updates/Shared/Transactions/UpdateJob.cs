using System.IO.Compression;
using System.Text;
using System.Text.Json;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

namespace EndfieldLogs.Runtime.Updates;

public sealed class DeltaMismatch(string message) : IOException(message);

/// <summary>Only fixed locations under the actual executable directory are update targets.</summary>
public sealed class UpdateJob
{
    public string RootPath { get; }
    public string Id { get; }
    public string Folder => Inside(RootPath, Work + "/" + Id);
    public string At(string relative) => Inside(Folder, relative);
    public string Installed(string relative) => Inside(RootPath, relative);
    public string Active => Installed(Work + "/active");
    public string Recovery => At("Recover.exe");

    public UpdateJob(string root, string id)
    {
        Root(root);
        Require(Guid.TryParseExact(id, "N", out _), "更新事务编号无效");
        RootPath = root;
        Id = id;
    }

    // A queued job has not touched the installation. Only an active job needs rollback.
    private const string Pending = Work + "/pending";

    public void Schedule()
    {
        Require(!File.Exists(Active), "上次更新未完成");
        Save(Installed(Pending), Encoding.ASCII.GetBytes(Id), overwrite: false);
    }

    public static UpdateJob? Scheduled(string root)
    {
        var path = Inside(root, Pending);
        if (!File.Exists(path)) return null;
        Root(root);
        try { return new(root, Encoding.ASCII.GetString(Read(path, 32))); }
        catch (InvalidDataException)
        {
            // An unreadable ID must neither select a directory nor block the next update.
            File.Move(path, path + ".invalid-" + Guid.NewGuid().ToString("N"));
            throw;
        }
    }

    public void Unschedule()
    {
        var path = Installed(Pending);
        Require(Encoding.ASCII.GetString(Read(path, 32)) == Id, "待安装任务已变化");
        File.Delete(path);
    }

    public static UpdateJob Create(string root)
    {
        var job = new UpdateJob(root, Guid.NewGuid().ToString("N"));
        Require(!File.Exists(job.Active) && !Directory.Exists(job.Folder), "已有更新事务，请先恢复");
        Require(!File.Exists(job.Installed(Pending)), "已有下次启动时安装的更新");
        Directory.CreateDirectory(job.Folder);
        return job;
    }

    public Distribution Current(string version)
    {
        var installed = Distribution.Parse(Read(Installed(Manifest)));
        Require(installed.Version == version, "当前安装版本与清单不一致");
        Require(installed.Files[Helper].Matches(Installed(Helper)), "独立更新器缺失或已更改");
        return installed;
    }

    public static void CheckBase(Distribution current, PackageInfo package)
    {
        Require(VersionOrder(current.Version).CompareTo(VersionOrder(package.Version)) < 0, "只允许升级至更高版本");
        if (package.From != null && (package.From != current.Version || package.BaseHash != current.Digest))
            throw new DeltaMismatch("当前安装与差量所需版本不符");
    }

    public UpdatePlan Prepare(Distribution current, PackageInfo package, CancellationToken token)
    {
        CheckBase(current, package);
        using var stream = File.OpenRead(At("package.zip"));
        Require(stream.Length == package.Zip.Size && Hash(stream) == package.Zip.Hash, "更新包校验失败");
        stream.Position = 0;
        using ZipArchive zip = new(stream, ZipArchiveMode.Read);
        Require(zip.Entries.Count <= MaxFiles + 2, "文件数量超限");
        var targetBytes = ReadEntry(zip.GetEntry(Manifest));
        Require(Hash(targetBytes) == package.TargetHash, "更新包清单与签名不符");
        var target = Distribution.Parse(targetBytes);
        Require(target.Version == package.Version, "目标版本不符");
        var plan = new UpdatePlan(this, current, target);
        var delta = package.From != null;
        if (delta)
        {
            using var doc = JsonDocument.Parse(ReadEntry(zip.GetEntry("UPDATE.json")), new() { AllowDuplicateProperties = false });
            var data = doc.RootElement;
            Publisher.Identity(data);
            Require(data.Field("from") == current.Version && data.Field("version") == target.Version &&
                data.Field("base_manifest") == current.Digest && data.Field("target_manifest") == target.Digest
                && data.GetProperty("removed").EnumerateArray().Select(item => item.GetString()).Order(StringComparer.Ordinal)
                    .SequenceEqual(plan.Removed.Order(StringComparer.Ordinal)), "差量清单不符");
        }
        var expected = delta ? plan.Changed.ToHashSet(StringComparer.Ordinal) : target.Files.Keys.ToHashSet(StringComparer.Ordinal);
        if (delta) expected.Add("UPDATE.json");
        foreach (var entry in zip.Entries)
        {
            ValidatePath(entry.FullName);
            Require(expected.Remove(entry.FullName) && (entry.ExternalAttributes & 0x400) == 0 &&
                ((entry.ExternalAttributes >> 16) & 0xf000) is 0 or 0x8000, "压缩包包含重复、未知文件或链接");
            if (entry.FullName != "UPDATE.json")
                Require(entry.Length == target.Files[entry.FullName].Size, "压缩包文件大小不符");
        }
        Require(expected.Count == 0, "更新包缺少文件");
        plan.CheckInstallation(delta, token);
        Space(RootPath, plan.Changed.Sum(name => target.Files[name].Size) + current.Files[Helper].Size + (16 << 20));
        Save(At("original.json"), Read(Installed(Manifest)));
        Save(At("target.json"), targetBytes);
        var buffer = new byte[81920];
        foreach (var name in plan.Changed)
        {
            token.ThrowIfCancellationRequested();
            var file = At("stage/" + name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var source = zip.GetEntry(name)!.Open();
            using FileStream output = new(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            long remaining = target.Files[name].Size;
            while (remaining > 0)
            {
                token.ThrowIfCancellationRequested();
                int count = source.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
                if (count == 0) throw new InvalidDataException("更新包不完整");
                output.Write(buffer, 0, count);
                remaining -= count;
            }
            Require(source.ReadByte() < 0, "解压大小超限");
            output.Flush(true);
        }
        plan.CheckStage(token);
        File.Copy(Installed(Helper), Recovery);
        Require(current.Files[Helper].Matches(Recovery), "恢复程序校验失败");
        return plan;
    }

    private static byte[] ReadEntry(ZipArchiveEntry? entry)
    {
        if (entry == null || entry.Length is <= 0 or > MaxManifest) throw new InvalidDataException("缺少更新清单或清单过大");
        using var input = entry.Open();
        var data = new byte[entry.Length];
        input.ReadExactly(data);
        Require(input.ReadByte() == -1, "清单大小超限");
        return data;
    }

    public UpdatePlan Reload()
    {
        var original = Distribution.Parse(Read(At("original.json")));
        var target = Distribution.Parse(Read(At("target.json")));
        var package = PackageInfo.ReadSigned(Read(At("release.json"), 16384));
        CheckBase(original, package);
        Require(package.TargetHash == target.Digest && package.Version == target.Version &&
            original.Files[Helper].Matches(Recovery), "更新事务验证失败");
        return new(this, original, target);
    }

    public void Clean()
    {
        if (File.Exists(Active)) return;
        Root(RootPath);
        if (!Directory.Exists(Folder)) return;
        // Only remove known transaction files. Preserve unrelated additions even inside staging.
        void CleanTree(string area, string manifest)
        {
            var folder = At(area);
            if (!Directory.Exists(folder) || !File.Exists(At(manifest))) return;
            var known = Distribution.Parse(Read(At(manifest))).Files;
            void Visit(string directory)
            {
                NoLinks(directory);
                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    NoLinks(path);
                    if (Directory.Exists(path)) Visit(path);
                    else if (known.ContainsKey(Path.GetRelativePath(folder, path).Replace(Path.DirectorySeparatorChar, '/')))
                        File.Delete(path);
                }
                if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
            }
            Visit(folder);
        }
        CleanTree("stage", "target.json");
        CleanTree("backup", "original.json");
        foreach (var name in new[] { "Recover.exe", "package.zip", "result.txt", "release.json", "original.json", "target.json" })
            File.Delete(At(name));
        if (!Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
    }
}
