using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EndfieldLogs.Runtime.Configuration;
using Microsoft.Win32;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class SettingsPage : DockPanel
{
    private readonly SettingsStore settings;
    private readonly Action changed;
    private readonly Action<string> notify;
    private readonly Dictionary<string, TextBox> text = [];
    private readonly Dictionary<string, CheckBox> checks = [];
    private readonly ComboBox theme = new() { ItemsSource = new[] { "跟随系统", "浅色", "深色" }, MinWidth = 130 };
    private readonly Slider font = new() { Minimum = 80, Maximum = 180, TickFrequency = 5, IsSnapToTickEnabled = true, MinWidth = 110 };
    public SettingsPage(SettingsStore settings, Action changed, Action<string> notify, UpdatePanel updates, Action<bool>? hotkeyCapture = null, Action? resourceChanged = null)
    {
        this.settings = settings; this.changed = changed; this.notify = notify;
        Resources.MergedDictionaries.Add(new() { Source = new Uri("/EndfieldLogs-Enhanced;component/Presentation/CompactControls.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new() { Source = new Uri("/EndfieldLogs-Enhanced;component/Presentation/SettingsControls.xaml", UriKind.Relative) });
        var current = settings.Current; var service = current.Service;
        var save = Ui.Button("保存设置", Save, true);
        save.Margin = new(14, 0, 0, 0);
        DockPanel actions = new() { Margin = new(0, 10, 14, 8) };
        DockPanel.SetDock(save, Dock.Right); actions.Children.Add(save);
        var saveHint = Ui.Text("实验性选项自动保存，其他更改请点击保存设置。", 12);
        saveHint.VerticalAlignment = VerticalAlignment.Center;
        saveHint.Opacity = .8;
        actions.Children.Add(saveHint);
        DockPanel.SetDock(actions, Dock.Bottom); Children.Add(actions);
        StackPanel panel = new() { Margin = new(0, 0, 12, 0), MaxWidth = 1040 };
        Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        void Card(string title, UIElement body) =>
            panel.Children.Add(new PageCard(title, body) { Margin = new(0, 0, 0, 14) });

        var hint = Ui.Text("点击输入框后直接按下组合键。", 12);
        hint.Opacity = .8;
        DockPanel Labeled(string title)
        {
            DockPanel row = new() { Margin = new(0, 4, 0, 4) };
            var label = Ui.Text(title);
            label.Width = 116;
            label.Margin = new(0, 0, 12, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            return row;
        }
        void Field(Panel parent, string key, string label, string value, string? picker = null)
        {
            var shortcut = key.EndsWith("_hotkey", StringComparison.Ordinal);
            DockPanel row = shortcut ? new() { Margin = new(0, 0, 12, 6) } : Labeled(label);
            if (shortcut)
            {
                var title = Ui.Text(label);
                DockPanel.SetDock(title, Dock.Top);
                row.Children.Add(title);
            }
            TextBox entry = new() { Text = value, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new(9, 5, 9, 5), MinHeight = 32 };
            System.Windows.Automation.AutomationProperties.SetName(entry, label);
            text[key] = entry;
            if (picker is not null)
            {
                var button = Ui.Button("选择…", () =>
                {
                    if (picker == "folder")
                    { OpenFolderDialog dialog = new() { Title = label }; if (dialog.ShowDialog(Window.GetWindow(this)) == true) entry.Text = dialog.FolderName; }
                    else
                    { OpenFileDialog dialog = new() { Title = label, Filter = picker == "exe" ? "游戏程序|*.exe|所有文件|*.*" : "所有文件|*.*" }; if (dialog.ShowDialog(Window.GetWindow(this)) == true) entry.Text = dialog.FileName; }
                }); button.Margin = new(8, 0, 0, 0); DockPanel.SetDock(button, Dock.Right); row.Children.Add(button);
            }
            row.Children.Add(entry); parent.Children.Add(row);
            if (shortcut)
            {
                entry.GotKeyboardFocus += (_, _) => { hotkeyCapture?.Invoke(true); entry.SelectAll(); hint.Text = "正在录入，请按下组合键。按 Tab 或点击其他位置结束。"; };
                entry.LostKeyboardFocus += (_, _) => { hint.Text = "点击输入框后直接按下组合键。"; hotkeyCapture?.Invoke(false); };
                entry.PreviewKeyDown += (_, args) =>
                {
                    var pressed = args.Key == Key.System ? args.SystemKey : args.Key;
                    if (pressed == Key.Tab) return;
                    args.Handled = true;
                    if (pressed is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
                    var modifiers = Keyboard.Modifiers;
                    var name = pressed switch { Key.Escape => "Esc", Key.Return => "Return", Key.OemMinus => "-", Key.OemPlus => "=", Key.OemComma => ",", Key.OemPeriod => ".", Key.OemQuestion => "/", Key.OemSemicolon => ";", Key.OemQuotes => "'", Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]", Key.OemPipe => "\\", Key.OemTilde => "`", _ => pressed.ToString() };
                    if (pressed >= Key.D0 && pressed <= Key.D9) name = ((int)pressed - (int)Key.D0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    entry.Text = (modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (modifiers.HasFlag(ModifierKeys.Alt) ? "Alt+" : "")
                        + (modifiers.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + (modifiers.HasFlag(ModifierKeys.Windows) ? "Meta+" : "") + name;
                    entry.CaretIndex = entry.Text.Length;
                };
            }
        }
        void Check(string key, string label, bool value, Panel parent)
        {
            CheckBox box = new() { Content = label, IsChecked = value, Margin = new(0, 4, 14, 4),
                VerticalContentAlignment = VerticalAlignment.Center };
            checks[key] = box;
            parent.Children.Add(box);
        }

        StackPanel general = new();
        WrapPanel appearance = new();
        var themeRow = Labeled("界面主题");
        theme.SelectedIndex = current.ThemeMode switch { "light" => 1, "dark" => 2, _ => 0 };
        themeRow.Children.Add(theme);
        themeRow.Margin = new(0, 0, 28, 6);
        appearance.Children.Add(themeRow);
        DockPanel scale = new() { Width = 300, Margin = new(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
        var percentage = Ui.Text("");
        percentage.TextAlignment = TextAlignment.Right;
        percentage.MinWidth = 58;
        DockPanel.SetDock(percentage, Dock.Right);
        scale.Children.Add(percentage);
        scale.Children.Add(Ui.Text("字号比例  "));
        font.VerticalAlignment = VerticalAlignment.Center;
        font.ValueChanged += (_, _) => percentage.Text = $"{font.Value:0}%";
        font.Value = current.FontPercent;
        percentage.Text = $"{font.Value:0}%";
        scale.Children.Add(font);
        appearance.Children.Add(scale);
        general.Children.Add(appearance);
        WrapPanel basics = new();
        Check("avatars", "显示角色头像", current.ShowCharacterAvatars, basics);
        Check("updates", "启动时检查更新", current.CheckUpdatesOnStart, basics);
        Check("capture", "启动时开始抓包", current.StartCaptureOnLaunch, basics);
        general.Children.Add(basics);
        Card("界面与启动", general);

        StackPanel experiment = new();
        StackPanel resourceRow = new() { Orientation = Orientation.Horizontal };
        StackPanel details = new() { Visibility = Visibility.Collapsed, Margin = new(22, 2, 0, 10) };
        Check("resource", "计算附着伤害贡献", service.ResourceAttribution, resourceRow);
        var gear = Ui.Button("\uE713", () =>
            details.Visibility = details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        gear.FontFamily = new("Segoe MDL2 Assets");
        gear.Padding = new(7);
        gear.Margin = new(9, 0, 0, 2);
        gear.ToolTip = "详细设置";
        System.Windows.Automation.AutomationProperties.SetName(gear, "附着伤害贡献详细设置");
        resourceRow.Children.Add(gear);
        experiment.Children.Add(resourceRow);
        var example = Ui.Text("猛击消耗陈千语施加的破防时，她会分得部分猛击贡献。切换后自动更新当前伤害浮窗。", 12);
        example.Opacity = .8;
        experiment.Children.Add(example);
        Check("reaction_trigger", "异色附着触发异常时，最后施加附着的干员权重 +1",
            service.ResourceWeights.IncludeReactionTrigger, details);
        details.Children.Add(Ui.Text("例如，寒冷附着触发冻结后，施加寒冷的干员也参与后续碎冰的分配。", 12));
        Check("skill_converter", "技能将附着转为异常时，施放技能的干员权重 +1",
            service.ResourceWeights.IncludeSkillConverter, details);
        details.Children.Add(Ui.Text("每次技能转换额外加 1 份。明河奔霆自带的 1 份始终保留，开启后共计 2 份。", 12));
        details.Children.Add(Ui.Text("两项只影响异常作为资源产生的后续收益，不改变异常本身的伤害或增益分配。", 12));
        foreach (var note in details.Children.OfType<TextBlock>())
        {
            note.Opacity = .78;
            note.Margin = new(25, 0, 0, 6);
        }
        experiment.Children.Add(details);
        Card("实验性选项", experiment);
        foreach (var key in new[] { "resource", "reaction_trigger", "skill_converter" })
            checks[key].Click += (_, _) => CommitResourceOptions(resourceChanged ?? changed);

        StackPanel keys = new();
        System.Windows.Controls.Primitives.UniformGrid shortcuts = new() { Columns = 3 };
        shortcuts.SizeChanged += (_, _) => shortcuts.Columns = Math.Clamp((int)(shortcuts.ActualWidth / (font.FontSize * 13)), 1, 3);
        Field(shortcuts, "overlays_hotkey", "显示或隐藏悬浮窗", current.ToggleOverlaysHotkey);
        Field(shortcuts, "gui_hotkey", "显示或隐藏主窗口", current.ToggleGuiHotkey);
        Field(shortcuts, "recording_hotkey", "启停记录", current.ToggleRecordingHotkey);
        keys.Children.Add(shortcuts);
        keys.Children.Add(hint);
        Card("快捷键", keys);

        StackPanel capture = new();
        WrapPanel options = new() { Margin = new(0, 0, 0, 6) };
        Check("input", "随伤害日志同步记录输入", current.StartInputRecordingOnLaunch || current.InputRecordingEnabled, options);
        Check("merge", "合并多阶段敌方战斗", service.MergeMultiPhaseEnemyBattles, options);
        capture.Children.Add(options);
        Field(capture, "game", "游戏程序", Path.Combine(service.NativeGameDirectory, service.GameExecutable), "exe");
        Field(capture, "logs", "日志目录", service.LogDirectory, "folder");
        StackPanel advanced = new() { Margin = new(0, 8, 0, 0) };
        Field(advanced, "device", "Npcap 设备", service.NpcapDevice);
        text["device"].ToolTip = "填写 auto 自动选择设备";
        Field(advanced, "port", "WebSocket 端口", service.WebSocketPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Field(advanced, "rsa", "抓包运行密钥文件", service.RsaKeyPath, "file");
        Field(advanced, "names", "角色名称索引", service.NameIndexPath, "file");
        Check("debug", "保存抓包诊断信息", service.DebugEnabled, advanced);
        Field(advanced, "debug_dir", "诊断目录", service.DebugDirectory, "folder");
        advanced.Visibility = Visibility.Collapsed;
        var expand = Ui.Button("高级设置  ⌄", () => advanced.Visibility =
            advanced.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        expand.Click += (_, _) => expand.Content = advanced.Visibility == Visibility.Visible ? "收起高级设置  ⌃" : "高级设置  ⌄";
        expand.Margin = new(0, 8, 0, 0);
        capture.Children.Add(expand);
        capture.Children.Add(advanced);
        Card("抓包与记录", capture);
        Card("关于与更新", updates);
    }

    private void CommitResourceOptions(Action apply)
    {
        var previous = settings.Current;
        try
        {
            settings.Update(current => current with { Service = current.Service with
            {
                ResourceAttribution = checks["resource"].IsChecked == true,
                ResourceWeights = new(checks["reaction_trigger"].IsChecked == true, checks["skill_converter"].IsChecked == true),
            } });
        }
        catch (Exception error)
        {
            settings.Update(_ => previous, save: false);
            checks["resource"].IsChecked = previous.Service.ResourceAttribution;
            checks["reaction_trigger"].IsChecked = previous.Service.ResourceWeights.IncludeReactionTrigger;
            checks["skill_converter"].IsChecked = previous.Service.ResourceWeights.IncludeSkillConverter;
            notify("实验性选项保存失败，已恢复原设置。" + error.Message);
            return;
        }
        apply();
    }
    internal void Save()
    {
        try
        {
            var game = Path.GetFullPath(text["game"].Text.Trim());
            if (!int.TryParse(text["port"].Text, out var port) || port is < 1 or > 65535) throw new InvalidDataException("WebSocket 端口范围为 1–65535");
            string PathValue(string key) => Path.GetFullPath(text[key].Text.Trim());
            settings.Update(current => current with
            {
                ThemeMode = theme.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" }, FontPercent = (int)font.Value,
                ShowCharacterAvatars = checks["avatars"].IsChecked == true, CheckUpdatesOnStart = checks["updates"].IsChecked == true,
                StartCaptureOnLaunch = checks["capture"].IsChecked == true, StartInputRecordingOnLaunch = checks["input"].IsChecked == true,
                InputRecordingEnabled = checks["input"].IsChecked == true,
                ToggleOverlaysHotkey = text["overlays_hotkey"].Text.Trim(), ToggleGuiHotkey = text["gui_hotkey"].Text.Trim(),
                ToggleRecordingHotkey = text["recording_hotkey"].Text.Trim(),
                Service = current.Service with
                {
                    GameExecutable = Path.GetFileName(game), NativeGameDirectory = Path.GetDirectoryName(game)!,
                    LogDirectory = PathValue("logs"), NpcapDevice = text["device"].Text.Trim(), WebSocketPort = port,
                    RsaKeyPath = PathValue("rsa"), NameIndexPath = PathValue("names"), DebugEnabled = checks["debug"].IsChecked == true,
                    DebugDirectory = PathValue("debug_dir"),
                    MergeMultiPhaseEnemyBattles = checks["merge"].IsChecked == true,
                },
            });
            changed(); notify("设置已保存；采集路径和端口在下次启动抓包时应用。");
        }
        catch (Exception error) { notify("保存设置失败：" + error.Message); }
    }
}
