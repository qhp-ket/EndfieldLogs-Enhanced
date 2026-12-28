using System.IO;
using System.Windows;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Services;

namespace EndfieldLogs.Desktop;

internal static class ProductApplication
{
    internal static string ResolveRoot(string? requested = null)
    {
        if (requested is not null) return Path.GetFullPath(requested);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "_internal", "data", "resource-manifest.json"))) return directory.FullName;
        // A portable installation always owns its configuration beside the executable.
        return AppContext.BaseDirectory;
    }
    internal static MainWindow CreateWindow(string root, SettingsStore settings, UpdateBoot? update = null)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        return new MainWindow(settings, new ResourceFiles(Path.Combine(root, "_internal")), update: update);
    }

    internal static int Run(string? requestedRoot = null, UpdateBoot? update = null)
    {
        try
        {
            var root = ResolveRoot(requestedRoot);
            SettingsCodec codec = new(new SettingsContext(root));
            SettingsStore settings = new(codec.Load(), codec);
            var window = CreateWindow(root, settings, update);
            return Application.Current.Run(window);
        }
        catch (Exception error)
        {
            using var failureLog = new RuntimeLog(Path.Combine(ResolveRoot(requestedRoot), ".dev-gui", "logs", "runtime.log"));
            failureLog.Write("程序启动失败", error);
            if (update == null) MessageBox.Show(error.Message, "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
