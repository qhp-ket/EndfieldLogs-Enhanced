using System.Diagnostics;
using System.Text;
using EndfieldLogs.Runtime.Updates;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

namespace EndfieldLogs.Updater;

internal static class Program
{
    private static int Main(string[] args)
    {
        UpdateJob? job = null;
        try
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            Require(folder.Parent?.Name == Work && folder.Parent.Parent != null, "更新器必须从事务目录启动");
            job = new(folder.Parent!.Parent!.FullName, folder.Name);
            Require(string.Equals(Environment.ProcessPath, job.Recovery, StringComparison.OrdinalIgnoreCase), "更新器路径无效");
            using var guard = File.Open(job.Installed(Work + "/lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var plan = job.Reload();
            if (args.Length == 0 || args is ["--recover", _, _, _])
            {
                if (args.Length != 0)
                {
                    using var parent = Parent(job, args);
                    using var recoverySignals = new UpdateSignals(args[3]);
                    recoverySignals.Ready.Set();
                    Require(parent.WaitForExit(30000), "请退出客户端后重试");
                }
                plan.Rollback();
                Report(job, "上次更新中断，已恢复旧版。");
                Restart(job);
                return 0;
            }
            Require(args is ["--install", _, _, _], "更新参数无效");
            using var host = Parent(job, args);
            using var signals = new UpdateSignals(args[3]);
            Require(!File.Exists(job.Active) && plan.Old.Files[Manifest].Matches(job.Installed(Manifest)), "原始清单不匹配");
            plan.CheckInstallation(false, default);
            plan.CheckStage(default);
            signals.Ready.Set();
            var wait = Stopwatch.StartNew();
            while (!signals.Accept.WaitOne(150))
                if (signals.Cancel.WaitOne(0) || host.HasExited || wait.Elapsed > TimeSpan.FromMinutes(3)) throw new IOException("未收到安全退出确认");
            if (!host.WaitForExit(30000) || host.ExitCode != 0)
                throw new IOException("主程序未确认安全退出，取消安装");
            try
            {
                plan.Apply();
                StartAndConfirm(plan);
            }
            catch (Exception ex)
            {
                if (File.Exists(job.Active)) plan.Rollback();
                Report(job, "更新失败，已保留旧版：" + ex.Message);
                Restart(job);
                return 1;
            }
            return 0;
        }
        catch (Exception error)
        {
            try { if (job != null && Directory.Exists(job.Folder)) Report(job, error.Message); }
            catch (Exception logError) { Console.Error.WriteLine(logError.Message); }
            return 2;
        }
    }

    private static void Report(UpdateJob job, string message) =>
        Save(job.At("result.txt"), Encoding.UTF8.GetBytes(message));

    private static Process Parent(UpdateJob job, string[] args)
    {
        var parent = Process.GetProcessById(int.Parse(args[1]));
        // Keep the original process handle alive for both WaitForExit and ExitCode.
        _ = parent.SafeHandle;
        Require(parent.StartTime.ToUniversalTime().Ticks == long.Parse(args[2]) &&
            string.Equals(parent.MainModule?.FileName, job.Installed(App), StringComparison.OrdinalIgnoreCase), "主程序身份验证失败");
        return parent;
    }

    private static Process Launch(UpdateJob job, params string[] args)
    {
        ProcessStartInfo info = new(job.Installed(App)) { WorkingDirectory = job.RootPath, UseShellExecute = false };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException("程序未启动");
    }

    private static void Restart(UpdateJob job)
    {
        using var process = Launch(job, "--rollback", job.Id);
    }

    private static void StartAndConfirm(UpdatePlan plan)
    {
        var job = plan.Job;
        using var signals = new UpdateSignals();
        using var child = Launch(job, "--updated", job.Id, signals.Key, plan.Target.Version);
        try
        {
            var timeout = Stopwatch.StartNew();
            while (!signals.Ready.WaitOne(150))
                if (child.HasExited || timeout.Elapsed > TimeSpan.FromSeconds(45)) throw new IOException("新版未完成启动检查");
            Require(!child.HasExited && string.Equals(child.MainModule?.FileName, job.Installed(App),
                StringComparison.OrdinalIgnoreCase), "新版启动身份无效");
            plan.Finish();
            signals.Accept.Set();
        }
        catch
        {
            // Only the unconfirmed child launched above. No automatic capture before acceptance.
            if (!child.HasExited) { child.Kill(); child.WaitForExit(10000); }
            throw;
        }
    }
}
