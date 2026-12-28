using EndfieldLogs.Runtime.Input;

namespace EndfieldLogs.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => UpdateHost.Run(args, () => Run(args));
    private static int Run(string[] args)
    {
        if (args is ["--input-worker", var name, var parent, var key] && int.TryParse(parent, out var pid))
        {
            try { return InputWorkerHost.ConnectAsync(name, pid, key).GetAwaiter().GetResult(); }
            catch (Exception) { return 1; }
        }
        if (args.Length == 0) return ProductApplication.Run();
        if (args is ["--root", var root]) return ProductApplication.Run(root);
        if (args is ["--overlays"]) return StandaloneOverlays.Run();
        if (args is ["--overlays", "--root", var overlayRoot]) return StandaloneOverlays.Run(overlayRoot);
        return 2;
    }
}
