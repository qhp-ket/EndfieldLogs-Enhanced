using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EndfieldLogs.Runtime.Configuration;
using Microsoft.Win32;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class SettingsPage : DockPanel
{
    private readonly SettingsStore settings;
    private readonly Action changed;
    private readonly Action<string> notify;
    private readonly Dictionary<string, TextBox> text = [];
    private readonly Dictionary<string, CheckBox> checks = [];
    private readonly ResourceShareEditor resourceShare, supportShare;
    private readonly ComboBox theme = new() { ItemsSource = new[] { "跟随系统", "浅色", "深色" }, MinWidth = 130 };
    private readonly Slider font = new() { Minimum = 80, Maximum = 180, TickFrequency = 5, IsSnapToTickEnabled = true, MinWidth = 110 };
    public SettingsPage(SettingsStore settings, Action changed, Action<string> notify, UpdatePanel updates, Action<bool>? hotkeyCapture = null, Action? resourceChanged = null)
    {
        this.settings = settings; this.changed = changed; this.notify = notify;
        Resources.MergedDictionaries.Add(new() { Source = new Uri("/EndfieldLogs-Enhanced;component/Presentation/CompactControls.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new() { Source = new Uri("/EndfieldLogs-Enhanced;component/Presentation/SettingsControls.xaml", UriKind.Relative) });
        var current = settings.Current; var service = current.Service;
        StackPanel panel = new() { Margin = new(0, 0, 12, 0), MaxWidth = 1040 };
        Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        void Card(string title, UIElement body, double verticalPadding = 14)
        {
            var heading = Ui.Text(title, 17);
            heading.Margin = new(9, 0, 0, 0);
            heading.FontWeight = FontWeights.SemiBold;
            System.Windows.Automation.AutomationProperties.SetHeadingLevel(heading,
                System.Windows.Automation.AutomationHeadingLevel.Level2);
            DockPanel header = new() { Margin = new(1, panel.Children.Count == 0 ? 8 : 22, 0, 9) };
            header.Children.Add(new Border
            {
                Width = 4, Margin = new(0, 3, 0, 3), CornerRadius = new(2),
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 153, 186))
            });
            header.Children.Add(heading);
            panel.Children.Add(header);
            var card = new PageCard(body, new Thickness(20, verticalPadding, 20, verticalPadding));
            System.Windows.Automation.AutomationProperties.SetLabeledBy(card, heading);
            panel.Children.Add(card);
        }

        var hint = Paragraph("点击输入框后直接按下组合键。", 12);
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
                title.Margin = new(0, 0, 0, 8);
                DockPanel.SetDock(title, Dock.Top);
                row.Children.Add(title);
            }
            TextBox entry = new() { Text = value, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new(9, 5, 9, 5), MinHeight = 32 };
            System.Windows.Automation.AutomationProperties.SetName(entry, label);
            text[key] = entry;
            if (!shortcut)
            {
                var (save, commitField) = BindField(entry, key, label);
                DockPanel.SetDock(save, Dock.Right);
                row.Children.Add(save);
                if (picker != null)
                {
                    var button = Ui.Button("选择…", () =>
                    {
                        string? selected;
                        if (picker == "folder")
                        {
                            OpenFolderDialog dialog = new();
                            selected = dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FolderName : null;
                        }
                        else
                        {
                            OpenFileDialog dialog = new();
                            selected = dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
                        }
                        if (selected == null) return;
                        entry.Text = selected;
                        commitField();
                    });
                    button.Margin = new(8, 0, 0, 0);
                    DockPanel.SetDock(button, Dock.Right);
                    row.Children.Add(button);
                }
            }
            row.Children.Add(entry); parent.Children.Add(row);
            if (shortcut)
            {
                entry.GotKeyboardFocus += (_, _) => { hotkeyCapture?.Invoke(true); entry.SelectAll(); hint.Text = "正在录入，请按下组合键。按 Tab 或点击其他位置结束。"; };
                entry.IsReadOnly = true;
                entry.IsReadOnlyCaretVisible = true;
                entry.LostKeyboardFocus += (_, _) =>
                {
                    hint.Text = "点击输入框后直接按下组合键。";
                    try { SaveShortcut(entry, key); }
                    finally { hotkeyCapture?.Invoke(false); }
                };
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
            if (key is not ("reaction_trigger" or "skill_converter" or "mifu_kaitian"))
                box.Click += (_, _) => SaveToggle(key, box);
            parent.Children.Add(box);
        }

        Card("关于与更新", updates);
        StackPanel general = new();
        WrapPanel appearance = new();
        var themeRow = Labeled("界面主题");
        theme.SelectedIndex = current.ThemeMode switch { "light" => 1, "dark" => 2, _ => 0 };
        theme.SelectionChanged += (_, _) => SaveTheme();
        themeRow.Children.Add(theme);
        themeRow.Width = 282;
        themeRow.Margin = new(0, 0, 28, 6);
        appearance.Children.Add(themeRow);
        DockPanel scale = new() { Width = 334, Margin = new(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
        var percentage = Ui.Text("");
        percentage.TextAlignment = TextAlignment.Right;
        percentage.TextWrapping = TextWrapping.NoWrap;
        percentage.Width = 72;
        percentage.Margin = new();
        percentage.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(percentage, Dock.Right);
        scale.Children.Add(percentage);
        var fontLabel = Ui.Text("界面字号");
        fontLabel.Width = 104;
        fontLabel.Margin = new();
        fontLabel.VerticalAlignment = VerticalAlignment.Center;
        scale.Children.Add(fontLabel);
        scale.ToolTip = "战斗分析默认跟随界面字号，可在其显示设置中单独调整。浮窗字号单独设置。";
        System.Windows.Automation.AutomationProperties.SetName(font, "界面字号");
        font.VerticalAlignment = VerticalAlignment.Center;
        font.Value = current.FontPercent;
        percentage.Text = $"{font.Value:0}%";
        BindFont(percentage);
        scale.Children.Add(font);
        appearance.Children.Add(scale);
        general.Children.Add(appearance);
        WrapPanel basics = new() { Margin = new(0, 4, 0, 0) };
        Check("avatars", "显示角色头像", current.ShowCharacterAvatars, basics);
        Check("updates", "启动时检查更新", current.CheckUpdatesOnStart, basics);
        Check("capture", "启动时开始抓包", current.StartCaptureOnLaunch, basics);
        general.Children.Add(basics);
        Card("界面与启动", general);

        StackPanel experiment = new();
        void Option(string name, UIElement? body, string description, params Border[] sections)
        {
            if (experiment.Children.Count > 0)
            {
                Border divider = new() { Height = 1 };
                divider.SetResourceReference(BackgroundProperty, "PageCardBorder");
                experiment.Children.Add(divider);
            }
            var label = Ui.Text(name);
            label.FontWeight = FontWeights.Medium;
            label.Margin = new(0, 0, 10, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            DockPanel header = new() { Margin = new(0, 12, 0, 12) };
            StackPanel help = new() { Visibility = Visibility.Collapsed };
            help.Children.Add(Paragraph(description));
            foreach (var block in sections) help.Children.Add(block);
            var helpBox = Inset(help);
            helpBox.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = help });
            Expander? section = null;
            Button ActionButton(string text, Action<Button> click)
            {
                var button = Ui.Button(text, () => { });
                button.Click += (_, _) => click(button);
                System.Windows.Automation.AutomationProperties.SetName(button, name + text);
                button.Margin = new(8, 0, 0, 0);
                button.Padding = new(10, 3, 10, 3);
                button.MinHeight = 28;
                DockPanel.SetDock(button, Dock.Right);
                header.Children.Add(button);
                return button;
            }
            static void Active(Button button, bool active)
            {
                if (active)
                {
                    button.Background = System.Windows.Media.Brushes.Teal;
                    button.Foreground = System.Windows.Media.Brushes.White;
                }
                else
                {
                    button.ClearValue(Control.BackgroundProperty);
                    button.ClearValue(Control.ForegroundProperty);
                }
            }
            var about = ActionButton("算法说明", button =>
            {
                if (section != null) section.IsExpanded = false;
                help.Visibility = help.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                Active(button, help.Visibility == Visibility.Visible);
            });
            if (body != null)
            {
                section = new() { Header = header, Content = Inset(body) };
                section.SetResourceReference(StyleProperty, "AlgorithmSection");
                System.Windows.Automation.AutomationProperties.SetName(section, name);
                var configure = ActionButton("参数设置", _ => section.IsExpanded = !section.IsExpanded);
                section.Expanded += (_, _) =>
                {
                    help.Visibility = Visibility.Collapsed;
                    Active(about, false);
                    Active(configure, true);
                };
                section.Collapsed += (_, _) => Active(configure, false);
                experiment.Children.Add(section);
            }
            else experiment.Children.Add(header);
            header.Children.Add(label);
            experiment.Children.Add(helpBox);
        }
        StackPanel details = new();
        resourceShare = new(service.ResourceWeights.AttackerPercent, () => CommitResourceOptions(resourceChanged ?? changed),
            "伤害者分得的比例", value => $"剩余 {100 - value}% 分给资源提供区，再按各干员提供的资源权重分配。腐蚀、导电只分配各自的增益贡献。");
        details.Children.Add(resourceShare);
        Check("reaction_trigger", "异色附着触发异常时，最后施加附着的干员权重 +1",
            service.ResourceWeights.IncludeReactionTrigger, details);
        details.Children.Add(Ui.Text("例如，施加寒冷附着触发冻结的干员也能分得后续碎冰的贡献。", 12));
        Check("skill_converter", "技能将附着转为异常时，施放技能的干员权重 +1",
            service.ResourceWeights.IncludeSkillConverter, details);
        details.Children.Add(Ui.Text("仅对转化部分加权。明河奔霆自带的一级导电归明河，庄方宜连携因已有导电增加的一级归原导电来源。", 12));
        Check("mifu_kaitian", "弭弗「开天」继承「追形」消耗的破防来源", service.ResourceWeights.IncludeMifuKaitian, details);
        details.Children.Add(Ui.Text("关闭后，破防提供者只参与追形的猛击分配。", 12));
        foreach (var note in details.Children.OfType<TextBlock>())
        {
            note.Opacity = .78;
            Ui.SpaceLines(note);
            note.Margin = new(25, 1, 0, 10);
        }
        Option("附着资源贡献", details,
            "消耗附着等资源产生的收益，由伤害者和资源提供者共同分配。例如，弭弗的猛击消耗陈千语施加的破防时，陈千语会分得部分猛击贡献。",
            ResourceExamples());
        supportShare = new(service.ResourceWeights.DirectPercent, () => CommitResourceOptions(resourceChanged ?? changed),
            "直伤区分得的比例", value => $"增益提供者保留 {100 - value}% 的增益贡献。");
        Option("直伤归因贡献", supportShare,
            "伤害者与增益提供者都是伤害增益生效的必要条件。开启后，伤害者保留部分增益贡献。",
            HelpSection("示例", "队友使伤害从 100 提高到 120。直伤区分得增益的 50% 时，伤害者获得 110，队友获得 10。"));
        Option("自拐视为拐", null,
            "将伤害者自身提供的增益计入拐力区，与队友的增益共同分配。自拐较高的伤害者，总贡献可能显著提升。"
            + "\n源石技艺对增益的强化也按此规则分配。对骏卫施加的碎甲，骏卫的技艺算自拐，明河提供的技艺算外拐。"
            + "\n以下示例均关闭其他实验性选项。",
            AlgorithmExample("示例 1　弥弗自拐与骏卫碎甲",
                ("实际伤害", "弥弗发动攻击，基础伤害为 10 万，自身增伤 150%，骏卫的碎甲增伤 40%。\n实际伤害为 10 万 × 2.5 × 1.4 = 35 万。"),
                ("关闭", "弥弗保留 10 万 × 2.5 = 25 万，骏卫分得 10 万。"),
                ("开启", "弥弗保留基础直伤 10 万。其余 25 万按 ln(2.5) ∶ ln(1.4) 分配，弥弗分得 182,854，骏卫分得 67,146。"),
                ("贡献变化", "弥弗 250,000 → 282,854　　骏卫 100,000 → 67,146")),
            AlgorithmExample("示例 2　骏卫碎甲与明河源石技艺拐",
                ("技艺加成", "骏卫 200 点技艺，明河提供 45 点。技艺对四级碎甲的额外增幅由 19.20% 提高到约 21.58%。"),
                ("关闭", "明河只分得额外 45 点技艺带来的提升，占技艺贡献的 (21.58 − 19.20) ÷ 21.58 ≈ 11.0%。"),
                ("开启", "技艺贡献按点数分配，明河分得 45 ÷ (200 + 45) ≈ 18.4%。"),
                ("贡献变化", "骏卫 89.0% → 81.6%　　明河 11.0% → 18.4%")),
            HelpSection("搭配建议", "同时启用「附着资源贡献」时，建议一并开启「直伤归因贡献」，为资源分配保留更多直伤。"));
        Card("实验性选项", experiment, verticalPadding: 4);
        foreach (var key in new[] { "reaction_trigger", "skill_converter", "mifu_kaitian" })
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
    }

    private void CommitResourceOptions(Action apply)
    {
        var previous = settings.Current;
        try
        {
            settings.Update(current => current with { Service = current.Service with
            {
                ResourceWeights = new(checks["reaction_trigger"].IsChecked == true, checks["skill_converter"].IsChecked == true,
                    checks["mifu_kaitian"].IsChecked == true, resourceShare.Percent, supportShare.Percent),
            } });
        }
        catch (Exception error)
        {
            settings.Update(_ => previous, save: false);
            checks["reaction_trigger"].IsChecked = previous.Service.ResourceWeights.IncludeReactionTrigger;
            checks["skill_converter"].IsChecked = previous.Service.ResourceWeights.IncludeSkillConverter;
            checks["mifu_kaitian"].IsChecked = previous.Service.ResourceWeights.IncludeMifuKaitian;
            supportShare.Restore(previous.Service.ResourceWeights.DirectPercent);
            resourceShare.Restore(previous.Service.ResourceWeights.AttackerPercent);
            notify("实验性选项保存失败，已恢复原设置。" + error.Message);
            return;
        }
        apply();
    }
    private static TextBlock Paragraph(string text, double? size = null)
    {
        var block = Ui.Text(text, size);
        block.Margin = new();
        Ui.SpaceLines(block);
        return block;
    }

    private static Border Inset(UIElement content) => new()
    {
        Child = content, Padding = new(16, 12, 16, 12), Margin = new(0, 0, 0, 14),
        BorderThickness = new(3, 0, 0, 0), CornerRadius = new(3),
        BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 149, 176)),
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(16, 115, 140, 150))
    };

    private static Border ResourceExamples() => AlgorithmExample("干员示例",
        ("庄方宜", "导电提供者可分得青霆剑的部分伤害。"),
        ("莱万汀", "灼热附着提供者可分得消耗熔火带来的部分追加伤害和燃烧伤害。"),
        ("提弗洛斯", "启示和猎矢继承自然附着来源，提供者可分得部分连携、箭阵和强化射击收益。"),
        ("明河", "殷雷引爆和三潜增伤追溯电磁附着来源。强化导电独有的物理增伤归明河。"),
        ("诀", "附着提供者可分得普通腐蚀的部分减抗收益。提高上限和延长时间的收益归诀。"),
        ("弭弗、骏卫", "破防提供者可分得猛击、碎甲及其后续增伤的部分贡献。骏卫连携只分配首击之后的追加斩击。"),
        ("大潘", "破防提供者可分得大潘消耗破防后获得的物理增伤收益。"),
        ("洛茜、祀", "连携判定到附着消耗时，附着提供者可分得部分额外伤害。祀二潜的层数攻击加成也参与分配，五潜额外一层归祀。"),
        ("别礼、伊冯", "别礼的斩击增量和寒冷脆弱按消耗的附着分配。伊冯战技只分额外伤害，终结技只分消耗冻结的追加段。"),
        ("弧光、狼卫", "弧光消耗导电、狼卫消耗导电或燃烧时，状态提供者可分得部分追加攻击伤害。"),
        ("艾尔黛拉", "消耗腐蚀施加脆弱时，从脆弱收益中分配。冲撞本体和一潜强化归艾尔黛拉。"));

    private static Border AlgorithmExample(string title, params (string Name, string Detail)[] examples)
    {
        Grid rows = new();
        rows.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        rows.ColumnDefinitions.Add(new());
        foreach (var (name, description) in examples)
        {
            var line = rows.RowDefinitions.Count;
            rows.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var label = Paragraph(name);
            label.FontWeight = FontWeights.Medium;
            label.Margin = new(0, 4, 20, 4);
            Grid.SetRow(label, line);
            rows.Children.Add(label);
            FrameworkElement note;
            if (name == "贡献变化")
            {
                WrapPanel changes = new();
                foreach (var entry in description.Split("　　", StringSplitOptions.RemoveEmptyEntries))
                {
                    var delta = Paragraph(entry);
                    delta.FontWeight = FontWeights.SemiBold;
                    delta.Margin = new(0, 0, 20, 0);
                    changes.Children.Add(delta);
                }
                note = changes;
            }
            else note = Paragraph(description);
            note.Opacity = .94;
            note.Margin = new(0, 4, 0, 4);
            Grid.SetRow(note, line);
            Grid.SetColumn(note, 1);
            rows.Children.Add(note);
        }
        return HelpSection(title, rows);
    }

    private static Border HelpSection(string title, string text) => HelpSection(title, Paragraph(text));

    private static Border HelpSection(string title, UIElement body)
    {
        StackPanel content = new();
        var heading = Paragraph(title);
        heading.Margin = new(0, 0, 0, 6);
        heading.FontWeight = FontWeights.SemiBold;
        content.Children.Add(heading);
        content.Children.Add(new Border { Padding = new(12, 0, 0, 0), Child = body });
        Border section = new() { Child = content, BorderThickness = new(0, 1, 0, 0), Margin = new(0, 14, 0, 0), Padding = new(0, 13, 0, 0) };
        section.SetResourceReference(Border.BorderBrushProperty, "PageCardBorder");
        return section;
    }
}
