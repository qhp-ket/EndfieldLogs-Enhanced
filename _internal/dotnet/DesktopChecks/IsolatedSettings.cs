using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Desktop.Verification;

internal static class IsolatedSettings
{
    internal static void PrepareSettings(SettingsCodec codec)
    {
        // Do not read the user's configuration, acquire hotkeys, query releases or start capture/input.
        var initial = codec.Decode(new(new Dictionary<string, EvidenceValue>())) with
        {
            CheckUpdatesOnStart = false, StartCaptureOnLaunch = false, StartInputRecordingOnLaunch = false,
            ToggleGuiHotkey = "verification-disabled", ToggleOverlaysHotkey = "verification-disabled",
            ToggleRecordingHotkey = "verification-disabled",
            Overlays = new[] { "damage", "combo_skill", "uid_mask" }.Select(type => new OverlaySettings
                { SourceValue = type, Enabled = false, Hidden = true, ClickThrough = true }).ToArray(),
            ThemeMode = "dark", FontPercent = 100,
        };
        codec.Save(initial);
    }

    internal static void ValidateSettings(ApplicationSettings settings)
    {
        if (settings.StartCaptureOnLaunch || settings.StartInputRecordingOnLaunch || settings.CheckUpdatesOnStart
            || settings.Overlays.Any(entry => entry.Enabled) || settings.ToggleGuiHotkey != "verification-disabled"
            || settings.ToggleOverlaysHotkey != "verification-disabled"
            || settings.ToggleRecordingHotkey != "verification-disabled")
            throw new InvalidOperationException("启动检查的隔离配置不能开启采集、输入、快捷键或浮窗");
    }
}
