using System.Text;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

namespace EndfieldLogs.Runtime.Updates;

// The two authenticated inventories, staged files and atomic moves are the journal.
// No writable list of absolute destination paths or commands is consumed.
public sealed class UpdatePlan
{
    public UpdateJob Job { get; }
    public Distribution Old { get; }
    public Distribution Target { get; }
    public HashSet<string> Changed { get; }
    public string[] Removed { get; }

    internal UpdatePlan(UpdateJob job, Distribution original, Distribution target)
    {
        Job = job; Old = original; Target = target;
        Changed = target.Files.Keys.Where(k => original.Files.GetValueOrDefault(k) != target.Files[k]).ToHashSet(StringComparer.Ordinal);
        Removed = original.Files.Keys.Where(k => !target.Files.ContainsKey(k)).ToArray();
    }

    public void CheckInstallation(bool delta, CancellationToken token)
    {
        foreach (var (name, item) in Old.Files)
        {
            token.ThrowIfCancellationRequested();
            var file = Job.Installed(name);
            if (item.Matches(file))
            {
                if ((Changed.Contains(name) || !Target.Files.ContainsKey(name)) && File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly))
                    throw new IOException("发行文件只读：" + name);
                continue;
            }
            if (delta) throw new DeltaMismatch("本地文件不符合差量基础");
            Require(!File.Exists(file) && !Directory.Exists(file) && name != Manifest, "发行文件已修改，请备份后手动处理：" + name);
            if (Target.Files.GetValueOrDefault(name) == item) Changed.Add(name);
        }
        foreach (var name in Changed)
        {
            var path = Job.Installed(name);
            Require(!Directory.Exists(path) && (Old.Files.ContainsKey(name) || !File.Exists(path)),
                "新增文件与本地文件冲突：" + name);
        }
    }

    public void CheckStage(CancellationToken token)
    {
        foreach (var name in Changed)
        {
            token.ThrowIfCancellationRequested();
            Require(Target.Files[name].Matches(Job.At("stage/" + name)), "待安装文件校验失败：" + name);
        }
    }

    public void Validate(Distribution distribution)
    {
        foreach (var (name, item) in distribution.Files)
            Require(item.Matches(Job.Installed(name)), "安装后校验失败：" + name);
    }

    public void Apply()
    {
        Require(!File.Exists(Job.Active), "上次更新未完成");
        CheckInstallation(false, default);
        CheckStage(default);
        Space(Job.RootPath, 0);
        var replaced = Removed.Concat(Changed.Where(Old.Files.ContainsKey)).ToArray();
        foreach (var name in replaced)
        {
            var file = Job.Installed(name);
            if (!File.Exists(file)) continue;
            Require(!File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly), "发行文件只读：" + name);
            using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        Require(!Directory.Exists(Job.At("backup")), "事务备份目录已存在");
        Save(Job.Active, Encoding.ASCII.GetBytes(Job.Id));
        foreach (var name in replaced)
        {
            var file = Job.Installed(name);
            if (!File.Exists(file)) continue;
            var backup = Job.At("backup/" + name);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            File.Move(file, backup);
        }
        foreach (var name in Changed)
        {
            var file = Job.Installed(name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var staged = Job.At("stage/" + name);
            using var handle = File.Open(staged, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            Require(Hash(handle) == Target.Files[name].Hash, "待安装文件在交接后被修改：" + name);
            File.Move(staged, file);
        }
        Validate(Target);
    }

    public void Finish()
    {
        Require(Encoding.ASCII.GetString(Read(Job.Active, 32)) == Job.Id, "更新事务标记异常");
        File.Delete(Job.Active);
    }

    public void Rollback()
    {
        Require(Encoding.ASCII.GetString(Read(Job.Active, 32)) == Job.Id, "更新事务标记异常");
        foreach (var name in Changed.Concat(Removed).Reverse())
        {
            var backup = Job.At("backup/" + name);
            var file = Job.Installed(name);
            var previous = Old.Files.GetValueOrDefault(name);
            bool saved = File.Exists(backup);
            if (saved) Require(previous?.Matches(backup) == true, "备份验证失败：" + name);
            if (!saved && previous != null && previous.Matches(file)) continue;
            if (File.Exists(file))
            {
                Require(!File.Exists(Job.At("stage/" + name)) && Target.Files.GetValueOrDefault(name)?.Matches(file) == true,
                    "回滚遇到非发行文件：" + name);
                var staged = Job.At("stage/" + name);
                Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                File.Move(file, staged);
            }
            if (saved) File.Move(backup, file);
        }
        Require(Old.Files[Manifest].Matches(Job.Installed(Manifest)) && Old.Files[App].Matches(Job.Installed(App)),
            "旧版清单或程序损坏，请手动恢复");
        Finish();
    }
}
