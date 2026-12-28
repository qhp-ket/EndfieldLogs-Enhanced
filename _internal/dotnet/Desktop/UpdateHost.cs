using System.Diagnostics;
using System.IO;
using System.Text;
using EndfieldLogs.Runtime.Updates;
using EndfieldLogs.Desktop.Presentation;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

namespace EndfieldLogs.Desktop;

internal sealed class UpdateHost(Process worker, UpdateSignals signals) : IDisposable
{
    internal static string? Installation
    {
        get
        {
            if (Environment.ProcessPath is not { } path || Path.GetFileName(path) != App) return null;
            var root = Path.GetDirectoryName(path)!;
            return Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory).Equals(Path.Combine(root, "_internal", "app"),
                StringComparison.OrdinalIgnoreCase) ? root : null;
        }
    }

    internal static string? StartupNotice { get; private set; }

    private static bool InstallScheduled(string root)
    {
        UpdateJob? job = null;
        try
        {
            if (!File.Exists(Inside(root, Work + "/pending"))) return false;
            // A running instance or recorder still holds its read lease. Keep the queue intact.
            using (File.Open(Inside(root, Manifest), FileMode.Open, FileAccess.Read, FileShare.None)) { }
            job = UpdateJob.Scheduled(root);
            if (job == null) return false;
            var current = job.Current(UpdateCoordinator.Version);
            var plan = job.Reload();
            Require(current.Digest == plan.Old.Digest, "当前版本与待安装更新不匹配");
            // The native worker rechecks the installation and all staged files before Ready.
            using var host = Start(job);
            job.Unschedule();
            host.Accept();
            return true;
        }
        catch (Exception error)
        {
            StartupNotice = "未安装待更新版本：" + error.Message;
            if (job != null)
            {
                try
                {
                    if (UpdateJob.Scheduled(root)?.Id == job.Id) job.Unschedule();
                    job.Clean();
                }
                catch (Exception cleanup) { StartupNotice += "；" + cleanup.Message; }
            }
            return false;
        }
    }

    private static Process Launch(UpdateJob job, string mode, string? key = null)
    {
        using var parent = Process.GetCurrentProcess();
        var helper = Distribution.Parse(Read(job.At("original.json"))).Files[Helper];
        using var file = File.OpenRead(job.Recovery);
        Require(file.Length == helper.Size && Hash(file) == helper.Hash, "恢复程序验证失败");
        ProcessStartInfo start = new(job.Recovery) { WorkingDirectory = job.Folder, UseShellExecute = false };
        start.ArgumentList.Add(mode);
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        start.ArgumentList.Add(parent.StartTime.ToUniversalTime().Ticks.ToString());
        if (key != null) start.ArgumentList.Add(key);
        return Process.Start(start) ?? throw new IOException("更新器启动失败");
    }

    internal static UpdateHost Start(UpdateJob job)
    {
        var signals = new UpdateSignals();
        Process? worker = null;
        try
        {
            worker = Launch(job, "--install", signals.Key);
            var timer = Stopwatch.StartNew();
            while (!signals.Ready.WaitOne(150))
            {
                if (worker.HasExited)
                    throw new IOException(File.Exists(job.At("result.txt")) ? Encoding.UTF8.GetString(Read(job.At("result.txt"), 4096)) : "无法启动更新器");
                if (timer.Elapsed > TimeSpan.FromSeconds(90)) throw new TimeoutException("更新器准备超时");
            }
            return new(worker, signals);
        }
        catch { signals.Cancel.Set(); signals.Dispose(); worker?.Dispose(); throw; }
    }

    private bool accepted;
    internal void Accept()
    {
        Require(!worker.HasExited, "更新器提前退出，已取消安装");
        signals.Accept.Set();
        accepted = true;
    }

    public void Dispose() { if (!accepted) signals.Cancel.Set(); signals.Dispose(); worker.Dispose(); }

    internal static int Run(string[] args, Func<int> normal)
    {
        if (Installation is not { } root) return normal();
        try
        {
            if (args is ["--updated", var id, var key, var version])
            {
                var pending = new UpdateJob(root, id);
                Require(version == UpdateCoordinator.Version && Encoding.ASCII.GetString(Read(pending.Active, 32)) == id, "目标版本或事务不匹配");
                using var updatedLease = File.OpenRead(pending.Installed(Manifest));
                using var boot = new UpdateSignals(key);
                return ProductApplication.Run(update: new(pending, boot));
            }
            if (args is ["--rollback", var previous])
            {
                var restored = new UpdateJob(root, previous);
                Require(!File.Exists(restored.Active) && restored.Reload().Old.Files[Manifest].Matches(restored.Installed(Manifest)),
                    "无法确认已恢复的版本");
                using var restoredLease = File.OpenRead(restored.Installed(Manifest));
                return ProductApplication.Run(update: new(restored, null));
            }
            var active = Path.Combine(root, Work, "active");
            var gate = Path.Combine(root, Work, "lock");
            if (File.Exists(gate)) { using var unlocked = File.OpenRead(gate); }
            if (File.Exists(active))
            {
                var pending = new UpdateJob(root, Encoding.ASCII.GetString(Read(active, 32)));
                pending.Reload();
                using var recoverySignals = new UpdateSignals();
                using var recovery = Launch(pending, "--recover", recoverySignals.Key);
                Require(recoverySignals.Ready.WaitOne(TimeSpan.FromSeconds(20)), "恢复程序未就绪，请退出后运行 Recover.exe");
                return 0;
            }
            if (args.Length == 0 && InstallScheduled(root)) return 0;
            // Each portable process (including a recorder) holds a read lease. Installation
            // requires exclusive access after the original process has actually exited.
            using var lease = File.Exists(Path.Combine(root, Manifest)) ? File.OpenRead(Path.Combine(root, Manifest)) : null;
            return normal();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}

internal sealed record UpdateBoot(UpdateJob Job, UpdateSignals? Signals)
{
    public void Confirm(MainWindow window)
    {
        if (Signals != null)
        {
            Signals.Ready.Set();
            if (!Signals.Accept.WaitOne(TimeSpan.FromSeconds(12))) throw new IOException("更新提交失败");
            window.Notify("已更新至 " + UpdateCoordinator.Version);
        }
        else window.Notify(Encoding.UTF8.GetString(UpdateFiles.Read(Job.At("result.txt"), 8192)));
        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 20; i++)
            {
                try { Job.Clean(); return; }
                catch (IOException) { await Task.Delay(250); }
                catch (UnauthorizedAccessException) { await Task.Delay(250); }
            }
            _ = window.Dispatcher.InvokeAsync(() => window.Notify("请在退出后清理已完成的更新目录：" + Job.Folder));
        });
    }
}
