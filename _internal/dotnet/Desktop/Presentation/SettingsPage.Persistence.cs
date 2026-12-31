using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using EndfieldLogs.Desktop.Windows;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class SettingsPage
{
    // Commit only the edited value. Other fields may still contain unfinished paths or a partial port.
    private bool Commit(Func<ApplicationSettings, ApplicationSettings> update)
    {
        try { settings.Update(update); }
        catch (Exception error)
        {
            notify("保存设置失败：" + error.Message);
            return false;
        }
        try { changed(); }
        catch (Exception error) { notify("设置已保存，应用失败：" + error.Message); }
        return true;
    }

    private void SaveTheme()
    {
        var previous = settings.Current.ThemeMode;
        var mode = theme.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" };
        if (previous != mode && !Commit(x => x with { ThemeMode = mode }))
            theme.SelectedIndex = previous switch { "light" => 1, "dark" => 2, _ => 0 };
    }

    private void BindFont(TextBlock percentage)
    {
        bool dragging = false;
        void Save()
        {
            var percent = (int)font.Value;
            if (percent != settings.Current.FontPercent && !Commit(x => x with { FontPercent = percent }))
                font.Value = settings.Current.FontPercent;
        }
        font.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => dragging = true), true);
        font.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, args) =>
        {
            dragging = false;
            if (args.Canceled) font.Value = settings.Current.FontPercent;
            else Save();
        }), true);
        font.ValueChanged += (_, _) =>
        {
            percentage.Text = $"{font.Value:0}%";
            if (!dragging) Save();
        };
    }

    private void SaveToggle(string key, CheckBox box)
    {
        var value = box.IsChecked == true;
        if (!Commit(x => key switch
        {
            "avatars" => x with { ShowCharacterAvatars = value },
            "updates" => x with { CheckUpdatesOnStart = value },
            "capture" => x with { StartCaptureOnLaunch = value },
            "input" => x with { StartInputRecordingOnLaunch = value, InputRecordingEnabled = value },
            "merge" => x with { Service = x.Service with { MergeMultiPhaseEnemyBattles = value } },
            "debug" => x with { Service = x.Service with { DebugEnabled = value } },
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        })) box.IsChecked = !value;
    }

    private void SaveShortcut(TextBox entry, string key)
    {
        var current = settings.Current;
        var previous = key switch
        {
            "gui_hotkey" => current.ToggleGuiHotkey,
            "overlays_hotkey" => current.ToggleOverlaysHotkey,
            _ => current.ToggleRecordingHotkey,
        };
        var value = entry.Text.Trim();
        if (value == previous) return;
        if (ShellIntegration.Parse(value) == null)
        {
            entry.Text = previous;
            notify("快捷键格式无效，已恢复原设置。");
            return;
        }
        if (!Commit(x => key switch
        {
            "gui_hotkey" => x with { ToggleGuiHotkey = value },
            "overlays_hotkey" => x with { ToggleOverlaysHotkey = value },
            "recording_hotkey" => x with { ToggleRecordingHotkey = value },
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        })) entry.Text = previous;
    }

    private (Button Button, Action Save) BindField(TextBox entry, string key, string label)
    {
        var saved = entry.Text;
        Button button = null!;
        button = Ui.Button("保存", Save, true);
        void Save()
        {
            if (entry.Text == saved) return;
            var value = entry.Text.Trim();
            if (!Commit(x => x with { Service = EditField(x.Service, key, value) })) return;
            saved = value;
            entry.Text = value;
            button.Visibility = Visibility.Collapsed;
        }
        AutomationProperties.SetName(button, "保存" + label);
        button.Visibility = Visibility.Collapsed;
        button.Margin = new(8, 0, 0, 0);
        entry.TextChanged += (_, _) => button.Visibility = entry.Text == saved ? Visibility.Collapsed : Visibility.Visible;
        entry.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter) Save();
            else if (args.Key == Key.Escape) entry.Text = saved;
            else return;
            args.Handled = true;
        };
        return (button, Save);
    }

    private static ServiceSettings EditField(ServiceSettings current, string key, string value)
    {
        if (key == "device") return current with { NpcapDevice = value };
        if (key == "port")
        {
            if (!int.TryParse(value, out var port) || port is < 1 or > 65535)
                throw new InvalidDataException("WebSocket 端口范围为 1–65535");
            return current with { WebSocketPort = port };
        }
        var path = Path.GetFullPath(value);
        if (key is "game" or "rsa" or "names" && string.IsNullOrEmpty(Path.GetFileName(path)))
            throw new InvalidDataException("请指定文件名。");
        return key switch
        {
            "game" => current with { NativeGameDirectory = Path.GetDirectoryName(path)!, GameExecutable = Path.GetFileName(path) },
            "logs" => current with { LogDirectory = path },
            "rsa" => current with { RsaKeyPath = path },
            "names" => current with { NameIndexPath = path },
            "debug_dir" => current with { DebugDirectory = path },
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
    }
}
