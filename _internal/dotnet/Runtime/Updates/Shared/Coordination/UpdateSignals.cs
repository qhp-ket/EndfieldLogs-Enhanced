namespace EndfieldLogs.Runtime.Updates;

public sealed class UpdateSignals : IDisposable
{
    public string Key { get; }
    public EventWaitHandle Ready { get; }
    public EventWaitHandle Accept { get; }
    public EventWaitHandle Cancel { get; }
    public UpdateSignals(string? key = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        Key = key ?? Guid.NewGuid().ToString("N");
        UpdateFiles.Require(Guid.TryParseExact(Key, "N", out _), "更新握手编号无效");
        EventWaitHandle Open(string suffix)
        {
            var name = @"Local\EndfieldLogs-" + Key + suffix;
            return key == null ? new(false, EventResetMode.ManualReset, name) : EventWaitHandle.OpenExisting(name);
        }
        Ready = Open("-ready");
        Accept = Open("-accept");
        Cancel = Open("-cancel");
    }

    public void Dispose() { Ready.Dispose(); Accept.Dispose(); Cancel.Dispose(); }
}
