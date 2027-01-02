using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Desktop.Overlays;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    /// <summary>Render the actual product pages without HWNDs, foreground changes or hardware services.</summary>
    internal static int RunPageChecks(string output)
    {
        output = Path.GetFullPath(output); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        Dictionary<string, bool> checks = [];
        var temporary = Directory.CreateTempSubdirectory("endfield-page-layout-");
        Window? host = null;
        void Check(string name, bool value) { checks[name] = value; if (!value) throw new InvalidOperationException(name); }
        try
        {
            Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            host = new();
            var codec = new SettingsCodec(new(temporary.FullName)); var settings = new SettingsStore(codec.Decode((EvidenceObject)EvidenceJson.Parse("{}")), codec);
            var snapshot = (EvidenceObject)EvidenceJson.Parse("""{"battle":{"total_damage":3000,"total_dps":750,"duration_ms":4000},"participants":[{"character_key":"chr_0001_test","character_name":"角色甲","total_damage":2000,"max_hit":1200,"crit_hits":1,"hit_count":2},{"character_key":"chr_0002_test","character_name":"角色乙","total_damage":1000,"max_hit":1000,"crit_hits":0,"hit_count":1}]}""");
            using var history = new HistoryController(settings, new(Path.Combine(temporary.FullName, "cache")), (_, _) => Task.FromResult(snapshot));
            var path = Path.Combine(temporary.FullName, "trace_synthetic.log");
            File.WriteAllText(path, "[00:00:00.000] LOADOUT reason=squad\n[00:00:00.000] LOADOUT slot=0 char=chr_0001_test\n[00:00:01.100] HP_V2 #1 src=chr_0001_test atk=chr_0001_test tgt=eny_0001_test skill=chr_0001_test_normal_skill hit=100\n");
            var original = File.ReadAllBytes(path);
            history.ImportFilesAsync([path]).GetAwaiter().GetResult(); history.Drain();
            Check("history_fixture_indexes", history.Records.Count == 1);
            var requests = 0; var returnedLive = 0; var summary = new BattleSummaryView();
            HistoryPage page = new(history, task => { requests++; task.GetAwaiter().GetResult(); }, message => throw new InvalidOperationException(message), () => { returnedLive++; history.ReturnLive(); }, summary, settings: settings);
            Button FindButton(FrameworkElement root, string text) => Descendants<Button>(root).Single(button => Equals(button.Content, text));
            void Layout(FrameworkElement content, string theme, double width, double height, int font = 100)
            {
                host.Content = content; Ui.ApplyAppearance(host, theme, font);
                content.Measure(new(width, height)); content.Arrange(new(0, 0, width, height)); content.UpdateLayout();
                Check("no_native_window_" + theme + "_" + width + "_" + font, PresentationSource.FromVisual(host) is null);
            }
            void Save(FrameworkElement content, string name, double width = 940, double height = 720)
            {
                RenderTargetBitmap bitmap = new((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
                DrawingVisual backdrop = new(); using (var drawing = backdrop.RenderOpen()) drawing.DrawRectangle(host.Background, null, new(0, 0, width, height));
                bitmap.Render(backdrop); bitmap.Render(content);
                PngBitmapEncoder png = new(); png.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(Path.ChangeExtension(output, "." + name + ".png")); png.Save(file);
            }
            CheckCompositionPages(Layout, Save, Check);
            CheckHitItemPages(codec, Layout, Save, Check);
            CheckTimelinePan(Layout, Check);
            CheckTimelineBuffs(Check);
            Layout(page, "light", 940, 720);
            var timelineResources = Descendants<CheckBox>(page).Single(box => Equals(box.Content, "附着资源贡献"));
            Check("history_resource_light", Equals(host.Foreground, timelineResources.Foreground) && timelineResources.IsChecked == false);
            Layout(page, "dark", 520, 720);
            Check("history_resource_dark", Equals(host.Foreground, timelineResources.Foreground));
            timelineResources.IsChecked = true;
            timelineResources.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("history_resource_waits_for_open", requests == 0 && codec.Load().TimelineResourceAttribution);
            var timelineSelf = Descendants<CheckBox>(page).Single(box => Equals(box.Content, "自拐视为拐"));
            Check("self_off_by_default", timelineSelf.IsChecked == false);
            timelineSelf.IsChecked = true;
            timelineSelf.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("self_readback", requests == 0 && codec.Load().TimelineSelfAttribution);
            timelineSelf.IsChecked = false;
            timelineSelf.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var timelineSupport = Descendants<CheckBox>(page).Single(box => Equals(box.Content, "直伤归因贡献"));
            Check("support_off_by_default", timelineSupport.IsChecked == false);
            Check("timeline_algorithm_guidance", new[] { timelineResources, timelineSupport, timelineSelf }.All(box =>
                box.ToolTip is string hint && hint.Contains("设置 → 实验性选项") && hint.Contains("下次打开")));
            timelineSupport.IsChecked = true;
            timelineSupport.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("timeline_both_pending", requests == 0 && codec.Load() is { TimelineSupportAttribution:true, TimelineResourceAttribution:true });
            timelineSupport.IsChecked = false;
            timelineSupport.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            timelineResources.IsChecked = false;
            timelineResources.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(page, "light", 940, 720);
            Check("history_empty_selection_disables_mutating_actions", !FindButton(page, "加载到伤害浮窗").IsEnabled && !FindButton(page, "重命名文件…").IsEnabled);
            var axisRequests = 0;
            page.EndaxisRequested += () => axisRequests++;
            var axisEntry = FindButton(page, "导入/导出Endaxis工程...");
            axisEntry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("axis_entry_without_record", axisRequests == 1 && axisEntry.IsEnabled && page.EndaxisSelection == null);
            HistoryRecord? axisRecord = null;
            page.EndaxisSelectionChanged += record => axisRecord = record;
            page.RefreshRows();
            Check("history_refresh_selects_first_record", history.SelectedRecords.Count == 1);
            Check("axis_export_selected_only", axisRecord == history.SelectedRecords.Single() && page.EndaxisSelection == axisRecord);
            axisEntry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("axis_single_entry", axisRequests == 2 && history.Records.Count == 1);
            Layout(page, "light", 940, 720);
            var list = page.RecordsTable;
            var row = (HistoryRow)list.SelectedItem;
            var card = (ListViewItem)list.ItemContainerGenerator.ContainerFromItem(row);
            Check("history_defaults_to_two_line_record_cards", list.View is null && Descendants<TextBlock>(card).Select(text => text.Text).SequenceEqual([row.Title, row.Description]));
            var display = Descendants<ComboBox>(page).Single();
            Check("history_brief_label", Equals(display.SelectedItem, "简略信息"));
            Check("history_missing_stage_falls_back_to_time", row.Name == row.Started && row.Title == $"{row.Started} · chr_0001_test");
            var named = new HistoryRow(row.Record with { DungeonName = "仪式旋流", SquadNames = ["弭弗", "明河", "陈千语", "余烬"] });
            Check("history_stage_and_squad", named.Name == "仪式旋流" && named.Title == "仪式旋流 · 弭弗、明河、陈千语、余烬");
            display.SelectedIndex = 1;
            Check("history_detail_table_retains_selection", list.View is GridView && ReferenceEquals(list.SelectedItem, row) && history.SelectedRecords.Count == 1);
            display.SelectedIndex = 0;
            Check("history_record_cards_retain_selection", list.View is null && ReferenceEquals(list.SelectedItem, row));
            CheckHistoryWheel(row, Check, view => Layout(view, "dark", 540, 265));
            HistoryList themedRecords = new();
            HistoryColumn.Add(themedRecords, "战斗", nameof(HistoryRow.Name), item => item.Name);
            themedRecords.Items.Add(row);
            themedRecords.Items.Add(named);
            themedRecords.SelectedIndex = 0;
            foreach (var cards in new[] { true, false })
            {
                themedRecords.SetRecordLayout(cards);
                foreach (var theme in new[] { "dark", "light" })
                {
                    Layout(themedRecords, theme, 480, 240);
                    var selectedItem = (ListViewItem)themedRecords.ItemContainerGenerator.ContainerFromIndex(0);
                    var normalItem = (ListViewItem)themedRecords.ItemContainerGenerator.ContainerFromIndex(1);
                    Check($"{theme}_history_{(cards ? "list" : "details")}_stage", cards
                        ? Descendants<TextBlock>(normalItem).First().Text == named.Title
                        : Descendants<HistoryCell>(normalItem).Single().Text == named.Name);
                    Brush[] TextBrushes(ListViewItem item) => cards
                        ? Descendants<TextBlock>(item).Select(text => text.Foreground).ToArray()
                        : Descendants<HistoryCell>(item).Select(cell => cell.Foreground).ToArray();
                    var normal = TextBrushes(normalItem); var selected = TextBrushes(selectedItem);
                    Check($"{theme}_history_{(cards ? "list" : "details")}_text_colors",
                        normal.Length > 0 && normal.All(brush => Equals(brush, host.Foreground))
                        && selected.Length > 0 && selected.All(brush => Equals(brush, themedRecords.FindResource(SystemColors.HighlightTextBrushKey))));
                }
            }
            Layout(page, "light", 940, 720);
            FindButton(page, "全选").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("history_select_all_updates_actions", history.SelectedRecords.Count == 1 && FindButton(page, "加载到伤害浮窗").IsEnabled && FindButton(page, "重命名文件…").IsEnabled);
            Check("history_original_directory_entry", FindButton(page, "打开所在文件夹").IsEnabled);
            var recordMenu = list.ContextMenu.Items.OfType<MenuItem>().ToArray();
            Check("history_record_menu", recordMenu.Any(item => Equals(item.Header, "重命名文件…") && item.InputGestureText == "F2")
                && recordMenu.Any(item => Equals(item.Header, "加载战斗时间轴"))
                && recordMenu.Any(item => Equals(item.Header, "打开所在文件夹")));
            Check("history_file_actions_are_icons", new[] { "重命名文件…", "打开所在文件夹", "从列表移除选中记录" }
                .Select(label => FindButton(page, label)).All(button => button.ContentTemplate != null &&
                    System.Windows.Automation.AutomationProperties.GetName(button) == (string)button.Content));
            FindButton(page, "加载到伤害浮窗").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            page.RefreshActivity();
            Check("history_accepts_loads_while_busy", history.Busy && FindButton(page, "加载到伤害浮窗").IsEnabled
                && FindButton(page, "加载战斗时间轴").IsEnabled && !FindButton(page, "重命名文件…").IsEnabled);
            history.Drain(); page.RefreshRows();
            Check("history_load_preserves_controller_path", requests == 1 && history.DisplayedKey is not null && history.Records[0].AnalysisLoaded);
            Layout(page, "light", 940, 720);
            Check("history_core_metrics_and_mvp", Descendants<TextBlock>(summary).Any(text => text.Text == "3,000.00") && Descendants<TextBlock>(summary).Any(text => text.Text == "角色甲"));
            var rankings = Descendants<DataGrid>(summary).Single().Items.OfType<HistoryRankingRow>().ToArray();
            Check("history_ranking_exact_existing_values", rankings.Length == 2 && rankings[0] is { Rank: 1, Damage: 2000, MaxDamage: 1200, CritRate: .5 } && rankings[1].Share == 1000d / 3000);
            var calls = new int[6];
            using OverlayManager overlays = new(settings, message => throw new InvalidOperationException(message));
            OverlaysPage overlayPage = new(settings, overlays, message => throw new InvalidOperationException(message));
            HomePage home = new(temporary.FullName, () => calls[0]++, () => calls[1]++, () => calls[2]++, () => calls[3]++, () => calls[4]++, () => calls[5]++);
            List<bool> captures = [];
            using UpdatePanel updates = new(settings, _ => { });
            var updateActions = updates.Children.OfType<WrapPanel>().SelectMany(row => row.Children.OfType<Button>()).ToArray();
            Check("update_button_and_progress", Equals(updateActions[0].Content, "检查更新") &&
                Equals(updateActions[1].Content, "一键更新") && !updateActions[1].IsEnabled &&
                updates.Children.OfType<ProgressBar>().Single().Visibility == Visibility.Collapsed);
            Check("update_result_below_actions", updates.Children.IndexOf(updates.Children.OfType<TextBlock>().Single())
                > updates.Children.IndexOf((WrapPanel)updateActions[0].Parent));
            var source = Descendants<ComboBox>(updates).Single();
            Check("update_automatic_first", Equals(source.Items[0], "自动检测") && Equals(source.Items[1], "GitHub 官方"));
            Check("update_defaults_official_and_quiet", Equals(source.SelectedItem, "GitHub 官方") && updates.Status.Length == 0 &&
                updates.Children.OfType<TextBlock>().All(t => t.Visibility == Visibility.Collapsed));
            for (var i = 0; i < source.Items.Count; i++)
            {
                source.SelectedIndex = i;
                Check("update_mirror_saved_" + i, codec.Decode(codec.Encode(settings.Current)).UpdateMirror ==
                    (i switch { 0 => "auto", 1 => "", _ => (string)source.Items[i] }));
                using var restored = new UpdatePanel(settings, _ => { });
                Check("update_source_restored_" + i, Descendants<ComboBox>(restored).Single().SelectedIndex == i);
            }
            source.SelectedItem = "GitHub 官方";
            Check("update_official_restored", settings.Current.UpdateMirror == "");
            var resourceChanges = 0;
            SettingsPage settingsPage = new(settings, () => { }, message => throw new InvalidOperationException(message),
                updates, captures.Add, () => resourceChanges++);
            var fontCodec = new SettingsCodec(new(Path.Combine(temporary.FullName, "font-drag")));
            SettingsStore fontStore = new(settings.Current with { FontPercent = 100 }, fontCodec);
            using var fontUpdates = new UpdatePanel(fontStore, _ => { });
            List<string> notices = [];
            var fonts = new SettingsPage(fontStore, () => Ui.ApplyAppearance(host, "dark", fontStore.Current.FontPercent),
                notices.Add, fontUpdates);
            MainNavigation fontNavigation = new();
            fontNavigation.AddPage(MainPage.Home, "首页", "\uE80F", new Grid());
            fontNavigation.AddPage(MainPage.Settings, "设置", "\uE713", fonts);
            fontNavigation.Select(MainPage.Settings);
            Layout(fontNavigation, "dark", 1160, 760);
            var interfaceSlider = Descendants<Slider>(fonts).Single(x => x.Maximum == 180);
            var body = Descendants<TextBlock>(fonts).Single(t => t.Text == "界面字号");
            Check("font_initial", body.FontSize == 13);
            Save(fontNavigation, "font-100", 1160, 760);
            var logs = Descendants<TextBox>(fonts).Single(x => System.Windows.Automation.AutomationProperties.GetName(x) == "日志目录");
            var saveLogs = Descendants<Button>(fonts).Single(x => System.Windows.Automation.AutomationProperties.GetName(x) == "保存日志目录");
            var originalLogs = logs.Text;
            Check("settings_no_footer", saveLogs.Visibility == Visibility.Collapsed &&
                !Descendants<Button>(fonts).Any(b => Equals(b.Content, "保存设置")));
            logs.Text = Path.Combine(temporary.FullName, "new-logs");
            var avatars = Descendants<CheckBox>(fonts).Single(x => Equals(x.Content, "显示角色头像"));
            avatars.IsChecked = !fontStore.Current.ShowCharacterAvatars;
            avatars.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("settings_autosave_isolated", saveLogs.Visibility == Visibility.Visible &&
                fontCodec.Load().ShowCharacterAvatars == avatars.IsChecked && fontCodec.Load().Service.LogDirectory == originalLogs);
            saveLogs.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("settings_inline_save", saveLogs.Visibility == Visibility.Collapsed && fontCodec.Load().Service.LogDirectory == logs.Text);
            var shortcut = Descendants<TextBox>(fonts).Single(x => System.Windows.Automation.AutomationProperties.GetName(x) == "启停记录");
            shortcut.Text = "Ctrl+Y";
            shortcut.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, shortcut, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Check("settings_hotkey_autosave", fontCodec.Load().ToggleRecordingHotkey == "Ctrl+Y" && notices.Count == 0);
            var port = Descendants<TextBox>(fonts).Single(x => System.Windows.Automation.AutomationProperties.GetName(x) == "WebSocket 端口");
            var savedPort = port.Text;
            port.Text = "70000";
            var savePort = Descendants<Button>(fonts).Single(x => System.Windows.Automation.AutomationProperties.GetName(x) == "保存WebSocket 端口");
            savePort.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("settings_reject_invalid_port", notices.Count == 1 && notices[0].Contains("65535") &&
                savePort.Visibility == Visibility.Visible && fontCodec.Load().Service.WebSocketPort.ToString() == savedPort);
            port.Text = savedPort;
            Check("settings_revert_hides_save", savePort.Visibility == Visibility.Collapsed);
            void StartFontDrag() => interfaceSlider.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0)
                { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragStartedEvent });
            void EndFontDrag(bool canceled) => interfaceSlider.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(0, 0, canceled)
                { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragCompletedEvent });
            var percentLabel = ((DockPanel)interfaceSlider.Parent).Children.OfType<TextBlock>().Single(t => t.Text == "100%");
            Rect SliderBounds() => new(interfaceSlider.TranslatePoint(new Point(), fontNavigation), interfaceSlider.RenderSize);
            fontNavigation.UpdateLayout();
            var initialBounds = SliderBounds();
            StartFontDrag();
            foreach (var value in new[] { 80, 180, 150 })
            {
                interfaceSlider.Value = value;
                fontNavigation.UpdateLayout();
                Check($"font_drag_stable_{value}", percentLabel.Text == $"{value}%" && body.FontSize == 13 &&
                    SliderBounds() == initialBounds && fontStore.Current.FontPercent == 100);
            }
            EndFontDrag(false);
            fontNavigation.UpdateLayout();
            Check("font_apply_on_release", body.FontSize == 19.5 && fontCodec.Load().FontPercent == 150);
            StartFontDrag();
            interfaceSlider.Value = 80;
            EndFontDrag(true);
            Check("font_cancel_drag", interfaceSlider.Value == 150 && percentLabel.Text == "150%" &&
                body.FontSize == 19.5 && fontCodec.Load().FontPercent == 150);
            Save(fontNavigation, "font-150", 1160, 760);
            Descendants<Button>(fonts).First(x => Equals(x.Content, "算法说明")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            fontNavigation.UpdateLayout();
            var sample = Descendants<TextBlock>(fonts).Single(t => t.Text.StartsWith("导电提供者可分得青霆剑"));
            Check("font_examples", sample.FontSize == 19.5 && Descendants<TextBlock>(fonts).Single(t => t.Text == "庄方宜").FontSize == 19.5);
            Save(fontNavigation, "font-examples", 1160, 760);
            interfaceSlider.Value = 100;
            Check("font_examples_live", sample.FontSize == 13 && fontCodec.Load().FontPercent == 100);
            interfaceSlider.Value = 150;
            fontNavigation.Select(MainPage.Home);
            Check("font_save", host.FontSize == 19.5 && fontCodec.Load().FontPercent == 150 &&
                fontCodec.Load().BattleFontPercent == settings.Current.BattleFontPercent);
            foreach (var (mode, scale) in new[] { ("light", 125), ("dark", 100) })
            {
                Layout(settingsPage, mode, 940, 1600, scale);
                var titles = Descendants<TextBlock>(settingsPage).Where(t =>
                    t.Text is "附着资源贡献" or "直伤归因贡献" or "自拐视为拐").ToArray();
                var buttons = Descendants<Button>(settingsPage).Where(b => Equals(b.Content, "算法说明")).ToArray();
                double Left(FrameworkElement item) => item.TranslatePoint(new Point(), settingsPage).X;
                Check(mode + "_algorithm_alignment", titles.Length == 3 && buttons.Length == 3 &&
                    titles.Max(Left) - titles.Min(Left) < 1 && buttons.Max(Left) - buttons.Min(Left) < 1);
                var cards = Descendants<PageCard>(settingsPage).ToArray();
                var algorithmCard = cards.Single(c => c.IsAncestorOf(buttons[2]));
                Check(mode + "_settings_section_hierarchy", cards.Length == 5 && cards.All(card =>
                    System.Windows.Automation.AutomationProperties.GetLabeledBy(card) is TextBlock heading &&
                    heading.FontSize > titles[0].FontSize * 1.2 && heading.FontWeight > titles[0].FontWeight &&
                    heading.TranslatePoint(new Point(0, heading.ActualHeight), card).Y <= -6));
                Check(mode + "_settings_algorithm_indent", Left(titles[0]) > Left(algorithmCard) + 14);
                Save(settingsPage, mode + "-algorithm-rows", 940, Math.Ceiling(algorithmCard.TranslatePoint(new Point(0, algorithmCard.ActualHeight), settingsPage).Y) + 5);
            }
            var algorithms = Descendants<Expander>(settingsPage).ToArray();
            Check("algorithms_order_collapsed", algorithms.Select(System.Windows.Automation.AutomationProperties.GetName)
                .SequenceEqual(["附着资源贡献", "直伤归因贡献"]) && algorithms.All(x => !x.IsExpanded));
            var about = Descendants<Button>(settingsPage).Where(b => b.Content as string == "算法说明").ToArray();
            Save(settingsPage, "settings-algorithms", 940, 760);
            var resourceHelp = Descendants<TextBlock>(settingsPage).Single(t => t.Text.StartsWith("消耗附着等资源产生"));
            var directHelp = Descendants<TextBlock>(settingsPage).Single(t => t.Text.StartsWith("伤害者与增益提供者都是"));
            static bool Open(TextBlock text) => ((Panel)text.Parent).Visibility == Visibility.Visible;
            var selfHelp = Descendants<TextBlock>(settingsPage).Single(t => t.Text.StartsWith("将伤害者自身提供"));
            about[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("self_help_independent", Open(selfHelp) && !Open(resourceHelp) && !Open(directHelp));
            static string[] Headings(TextBlock description) => ((Panel)description.Parent).Children.OfType<Border>()
                .Select(b => ((StackPanel)b.Child).Children.OfType<TextBlock>().First().Text).ToArray();
            Check("algorithm_help_sections", Headings(selfHelp).SequenceEqual(["示例 1　弥弗自拐与骏卫碎甲", "示例 2　骏卫碎甲与明河源石技艺拐", "搭配建议"])
                && Headings(directHelp).SequenceEqual(["示例"]));
            foreach (var (mode, width, scale) in new[] { ("dark", 940, 115), ("light", 540, 150) })
            {
                Layout(settingsPage, mode, width, 2400, scale);
                var helpCard = Descendants<PageCard>(settingsPage).Single(c => c.IsAncestorOf(selfHelp));
                Save(settingsPage, mode + "-self-worked", width,
                    Math.Ceiling(helpCard.TranslatePoint(new Point(0, helpCard.ActualHeight), settingsPage).Y) + 5);
            }
            Layout(settingsPage, "dark", 940, 1600);
            about[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("algorithm_help_collapsed", about.Length == 3 && !Open(resourceHelp) && !Open(directHelp));
            about[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("direct_help_independent", algorithms.All(x => !x.IsExpanded) && !Open(resourceHelp) && Open(directHelp));
            Layout(settingsPage, "dark", 940, 1600);
            Save(settingsPage, "dark-direct-worked", 940, 610);
            about[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            about[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("resource_help_independent", algorithms.All(x => !x.IsExpanded) && Open(resourceHelp) && !Open(directHelp));
            var parameters = Descendants<Button>(settingsPage).Where(b => Equals(b.Content, "参数设置")).ToArray();
            Check("algorithm_parameter_actions", parameters.Length == 2 && resourceHelp.LineHeight > 1.5 * resourceHelp.FontSize);
            parameters[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(settingsPage, "dark", 940, 1600);
            Save(settingsPage, "dark-resource-options", 940, 1000);
            Check("algorithm_options_separate", !Open(resourceHelp) && !Open(directHelp));
            var weights = Descendants<CheckBox>(settingsPage).Where(c => c.Content is string label && label.EndsWith("权重 +1", StringComparison.Ordinal)).ToArray();
            var kaitian = Descendants<CheckBox>(settingsPage).Single(c => c.Content is string label && label.Contains("「开天」"));
            Check("resource_options_expand", weights.Length == 2 && weights.Append(kaitian).All(c => c.IsChecked == true)
                && !algorithms[1].IsExpanded);
            Check("resource_no_global_switch", !Descendants<CheckBox>(settingsPage).Any(c => c.Content as string == "附着资源贡献"));
            var oldPath = settings.Current.Service.LogDirectory;
            var pathBox = Descendants<TextBox>(settingsPage).First(box => box.Text == oldPath);
            pathBox.Text = "unsaved";
            void Click(CheckBox box)
            {
                box.IsChecked = !box.IsChecked;
                box.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            Click(weights[0]);
            Check("resource_immediate_without_other_edits", resourceChanges == 1 &&
                !settings.Current.Service.ResourceWeights.IncludeReactionTrigger && settings.Current.Service.LogDirectory == oldPath &&
                codec.Load().Service == settings.Current.Service);
            Click(kaitian);
            Check("kaitian_immediate", resourceChanges == 2 &&
                settings.Current.Service.ResourceWeights is { IncludeMifuKaitian: false, IncludeReactionTrigger: false, IncludeSkillConverter: true } &&
                codec.Load().Service == settings.Current.Service);
            ResourceShareEditor Editor(string title) => Descendants<ResourceShareEditor>(settingsPage)
                .Single(editor => Descendants<TextBlock>(editor).Any(text => text.Text == title));
            var share = Editor("伤害者分得的比例");
            var percentage = Descendants<TextBox>(share).Single();
            var slider = Descendants<Slider>(share).Single();
            Check("resource_share_default", percentage.Text == "50" && slider.Value == 50);
            void CommitPercent() => percentage.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, percentage, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            percentage.Text = "37";
            Check("resource_share_preview", slider.Value == 37 && resourceChanges == 2);
            CommitPercent();
            Check("resource_share_entry", codec.Load().Service.ResourceWeights.AttackerPercent == 37 && resourceChanges == 3);
            slider.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            slider.Value = 60;
            slider.Value = 100;
            Check("resource_share_drag_preview", percentage.Text == "100" && resourceChanges == 3);
            slider.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Check("resource_share_drag_once", codec.Load().Service.ResourceWeights.AttackerPercent == 100 && resourceChanges == 4);
            percentage.Text = "abc";
            CommitPercent();
            Check("resource_share_invalid", percentage.Text == "100" && resourceChanges == 4);
            slider.Value = 0;
            Check("resource_share_zero", percentage.Text == "0" && codec.Load().Service.ResourceWeights.AttackerPercent == 0);
            slider.Value = 50;
            algorithms[1].IsExpanded = true;
            Layout(settingsPage, "dark", 940, 1600);
            var supportSlider = Descendants<Slider>(Editor("直伤区分得的比例")).Single();
            Check("support_share_default", supportSlider.Value == 50);
            supportSlider.Value = 35;
            Check("independent_support_share", codec.Load().Service.ResourceWeights is { DirectPercent:35, AttackerPercent:50 });
            supportSlider.Value = 50;
            Click(kaitian); Click(weights[0]);
            pathBox.Text = oldPath;
            Layout(settingsPage, "dark", 940, 960);
            Check("resource_share_width", slider.ActualWidth > 100);
            Save(settingsPage, "settings-dark", 940, 960);
            Layout(settingsPage, "light", 570, 860, 130);
            Save(settingsPage, "settings-narrow", 570, 860);
            algorithms[0].IsExpanded = false;
            Check("resource_options_collapse", algorithms[1].IsExpanded);
            algorithms[1].IsExpanded = false;
            var shortcutEdits = Descendants<TextBox>(settingsPage).Where(entry => entry.Text is "Ctrl+I" or "Ctrl+O" or "Ctrl+Shift+O").ToArray();
            Check("settings_three_shortcuts_include_recording", shortcutEdits.Length == 3);
            foreach (var edit in shortcutEdits)
            {
                edit.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, edit) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
                Check("settings_capture_hint_" + edit.Text, captures.Last() && Descendants<TextBlock>(settingsPage).Any(label => label.Text.StartsWith("正在录入", StringComparison.Ordinal)));
                edit.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, edit, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                Check("settings_capture_finished_" + edit.Text, !captures.Last() && !Descendants<TextBlock>(settingsPage).Any(label => label.Text.StartsWith("正在录入", StringComparison.Ordinal)));
            }
            Layout(home, "light", 940, 720);
            home.UpdateInput((EvidenceObject)EvidenceJson.Parse("""{"status":"recording","count":20,"lost":1,"input_received":{"key":12,"button":7},"input_filtered":{"key":2,"button":3},"path":"synthetic.input.jsonl"}"""));
            Check("home_input_counts_and_health", home.InputStatus.Text.Contains("键盘 10", StringComparison.Ordinal) && home.InputStatus.Text.Contains("鼠标 4", StringComparison.Ordinal) && home.InputStatus.Text.Contains("缺失 1", StringComparison.Ordinal) && ((string)home.InputStatus.ToolTip).Contains("synthetic.input.jsonl", StringComparison.Ordinal));
            foreach (var text in new[] { "启动抓包", "启用输入记录", "隐藏到托盘", "输入记录设置", "前往悬浮窗" }) FindButton(home, text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("home_commands_keep_independent_actions", calls.SequenceEqual([1, 1, 0, 1, 1, 1]) && !home.NewRecordingButton.IsEnabled);
            home.SetMembers([new(0, "chr_0001_test", "角色甲", true), new(1, "chr_0002_test", "角色乙"), new(2, "chr_0003_test", "角色丙"), new(3, "chr_0004_test", "角色丁")]);
            foreach (var theme in new[] { "dark", "light" })
            {
                Layout(home, theme, 940, 720);
                Check(theme + "_home_sections", Descendants<TextBlock>(home).Select(text => text.Text).Contains("状态和小队") && Descendants<TextBlock>(home).Any(text => text.Text == "战斗图像识别"));
                Check(theme + "_home_four_members", Descendants<TextBlock>(home).Count(text => text.Text.StartsWith('#') || text.Text == "队长") == 4);
                var hideButton = FindButton(home, "隐藏到托盘");
                var damageCard = Descendants<PageCard>(home).First();
                Check(theme + "_home_tray_button_gap", damageCard.TranslatePoint(new(), home).Y
                    - hideButton.TranslatePoint(new(0, hideButton.ActualHeight), home).Y >= 11);
                Save(home, theme + "-home");
                Layout(settingsPage, theme, 940, 1600); Save(settingsPage, theme + "-settings", 940, 1600);
                Check(theme + "_settings_control_contrast", Descendants<CheckBox>(settingsPage).All(box => box.Foreground is SolidColorBrush ink
                    && (theme == "dark" ? ink.Color.R > 180 : ink.Color.R < 100)));
                var recordingEdit = shortcutEdits.Single(edit => edit.Text == "Ctrl+I");
                recordingEdit.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, recordingEdit) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
                Check(theme + "_recording_hint_visible", Descendants<TextBlock>(settingsPage).Any(label => label.Text.StartsWith("正在录入", StringComparison.Ordinal)));
                settingsPage.UpdateLayout();
                Save(settingsPage, theme + "-recording-hotkey", 940, 1600);
                recordingEdit.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, recordingEdit, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                File.WriteAllText(Path.ChangeExtension(output, "." + theme + "-buttons.json"), JsonSerializer.Serialize(Descendants<Button>(home).Where(button => button.Content is string).Select(button => new { text = button.Content, width = button.ActualWidth, height = button.ActualHeight, desired_width = button.DesiredSize.Width })));
                Check(theme + "_home_button_bounds", Descendants<Button>(home).Where(button => button.Content is string).All(button => button.ActualHeight >= 30 && button.ActualHeight <= 44 && button.ActualWidth + button.Margin.Left + button.Margin.Right >= button.DesiredSize.Width - 1));
                Layout(page, theme, 940, 720); Save(page, theme + "-history");
                var load = FindButton(page, "加载到伤害浮窗");
                var live = FindButton(page, "返回实时");
                var timeline = FindButton(page, "加载战斗时间轴");
                var options = Descendants<TextBlock>(page).Single(x => x.Text == "本次加载选项：");
                var status = Descendants<TextBlock>(page).Single(x => x.Text.StartsWith("当前显示：历史记录 · "));
                var actionTop = timeline.TranslatePoint(default, page).Y;
                double Center(FrameworkElement e) => e.TranslatePoint(default, page).Y + e.ActualHeight / 2;
                Check(theme + "_history_timeline_options", options.TranslatePoint(default, page).X >= timeline.TranslatePoint(default, page).X + timeline.ActualWidth
                    && Math.Abs(Center(options) - Center(timeline)) < 2
                    && Descendants<CheckBox>(page).Where(box => box.Content as string is "附着资源贡献" or "直伤归因贡献" or "自拐视为拐")
                        .Count(box => box.TranslatePoint(default, page).X > options.TranslatePoint(default, page).X && Math.Abs(Center(box) - Center(timeline)) < 2) == 3);
                Check(theme + "_history_primary_actions", load.TranslatePoint(default, page).Y >= actionTop + timeline.ActualHeight
                    && Math.Abs(Center(load) - Center(live)) < 1 && Math.Abs(Center(status) - Center(live)) < 2
                    && load.TranslatePoint(default, page).X < live.TranslatePoint(default, page).X
                    && live.TranslatePoint(default, page).X < status.TranslatePoint(default, page).X
                    && !Equals(timeline.Background, load.Background));
                Check(theme + "_history_actions_between_summary_and_records",
                    actionTop >= summary.TranslatePoint(default, page).Y + summary.ActualHeight &&
                    actionTop + timeline.ActualHeight <= axisEntry.TranslatePoint(default, page).Y);
                Check(theme + "_history_list_uses_page_width", list.ActualWidth > 880 && list.ActualHeight >= 280);
                display.SelectedIndex = 1;
                page.UpdateLayout();
                Save(page, theme + "-history-table");
                display.SelectedIndex = 0;
                page.UpdateLayout();
                var historyRemoveColor = ((SolidColorBrush)FindButton(page, "从列表移除选中记录").Foreground).Color;
                Layout(overlayPage, theme, 1040, 900); Save(overlayPage, theme + "-overlays", 1040, 900);
                var removeColor = (SolidColorBrush)FindButton(overlayPage, "移除选中浮窗").Foreground;
                Check(theme + "_red_remove_icons", removeColor.Color.R > removeColor.Color.G + 80 &&
                    historyRemoveColor == removeColor.Color);
                Check(theme + "_overlay_geometry_read_only", Descendants<TextBox>(overlayPage).Length == 1);
                var toggles = Descendants<CheckBox>(overlayPage);
                Check(theme + "_overlay_state_group", toggles.Any(box => Equals(box.Content, "启用")) && toggles.Any(box => Equals(box.Content, "显示浮窗"))
                    && ReferenceEquals(System.Windows.Media.VisualTreeHelper.GetParent(toggles.Single(box => Equals(box.Content, "启用"))), System.Windows.Media.VisualTreeHelper.GetParent(toggles.Single(box => Equals(box.Content, "显示浮窗")))));
                Check(theme + "_overlay_multi_select_compact", toggles.Where(box => Equals(box.Content, "DMG") || Equals(box.Content, "rDMG")).All(box => VisualTreeHelper.GetParent(box) is WrapPanel));
                Layout(page, theme, 940, 720);
                Check(theme + "_history_table_contrast", Descendants<DataGridCell>(summary).All(cell => cell.Foreground is SolidColorBrush ink && (theme == "dark" ? ink.Color.R > 180 : ink.Color.R < 100)));
                var tableText = Descendants<DataGridCell>(summary).SelectMany(cell => Descendants<TextBlock>(cell))
                    .Concat(Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(summary).SelectMany(header => Descendants<TextBlock>(header)))
                    .Where(text => text.Text.Length > 0).ToArray();
                Check(theme + "_history_rendered_table_text_contrast", tableText.Length > 0
                    && tableText.All(text => text.Foreground is SolidColorBrush ink && (theme == "dark" ? ink.Color.R > 180 : ink.Color.R < 100)));
                Check(theme + "_history_sections", new[] { "核心数据", "伤害统计", "记录列表" }.All(title => Descendants<TextBlock>(page).Any(text => text.Text == title)));
                Layout(page, theme, 940, 720, 120);
                Save(page, theme + "-history-120");
                Check(theme + "_history_equal_buttons_and_row_gap", timeline.ActualHeight == load.ActualHeight
                    && timeline.ActualHeight == live.ActualHeight && timeline.ActualWidth == load.ActualWidth
                    && load.TranslatePoint(default, page).Y - timeline.TranslatePoint(default, page).Y - timeline.ActualHeight >= 11);
                Layout(home, theme, 520, 720, 150); Save(home, theme + "-home-narrow", 520, 720);
                Check(theme + "_home_large_font_no_horizontal_overflow", home.ExtentWidth <= home.ViewportWidth + 1);
                Layout(page, theme, 520, 720, 150); Save(page, theme + "-history-narrow", 520, 720);
                var scroll = Descendants<ScrollViewer>(page).First(); Check(theme + "_history_narrow_scrollable", scroll.ExtentHeight > scroll.ViewportHeight);
                Check(theme + "_history_large_font_columns", Descendants<DataGrid>(summary).Single().Columns[3].MinWidth >= 105);
                scroll.ScrollToBottom();
                page.UpdateLayout();
                Save(page, theme + "-history-tools", 520, 720);
                Check(theme + "_history_narrow_toolbar", scroll.ExtentWidth <= scroll.ViewportWidth + 1 &&
                    new[] { "导入 trace…", "导出 ZMDLogs 日志…", "导入/导出Endaxis工程...", "重命名文件…", "从列表移除选中记录" }
                        .Select(label => FindButton(page, label)).All(b => b.ActualWidth > 0 && b.TranslatePoint(default, page).X + b.ActualWidth <= 521));
                scroll.ScrollToTop();
                page.UpdateLayout();
                Layout(overlayPage, theme, 520, 720, 150); Save(overlayPage, theme + "-overlays-narrow", 520, 720);
                var overlayScroll = Descendants<ScrollViewer>(overlayPage).First();
                Check(theme + "_overlay_narrow_no_horizontal_overflow", overlayScroll.ExtentWidth <= overlayScroll.ViewportWidth + 1);
                Check(theme + "_overlay_setting_changes_allocate_no_windows", overlays.Windows.Count == 0);
            }
            CheckHudControls(codec, Check, Layout, Save);
            CheckOverlayEditor(codec, Check, Layout, Save);
            Layout(page, "light", 940, 720);
            FindButton(page, "返回实时").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); page.UpdateState();
            Check("history_return_live_action", returnedLive == 1 && history.DisplayedKey is null
                && Descendants<TextBlock>(page).Any(t => t.Text == "当前显示：实时日志"));
            recordMenu.Single(item => Equals(item.Header, "从列表移除选中记录")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check("history_remove_keeps_original", history.Records.Count == 0 && File.ReadAllBytes(path).SequenceEqual(original));
            VerifyHistoryInteractions(Check);
            VerifyEnergy(temporary.FullName, output, Check);
            var timelineReport = (EvidenceObject)EvidenceJson.Parse("""
                {"battle":{"duration_ms":10000},"participants":[{"character_key":"chr_0001_test","character_name":"长名称角色"}],
                 "casts":[{"character_key":"chr_0001_test","skill_key":"chr_0001_test_normal_skill","skill_name":"完整战技名称","ts_ms_from_start":1000,"end_ms_from_start":2000},
                   {"character_key":"chr_0001_test","skill_key":"chr_0001_test_combo_skill","ts_ms_from_start":3000,"end_ms_from_start":4000},
                   {"character_key":"chr_0001_test","skill_key":"chr_0001_test_ultimate_skill","ts_ms_from_start":5000}],
                 "timeline_events":[{"event_type":"damage","lane_type":"skill","source_character_key":"chr_0001_test","event_key":"chr_0001_test_ultimate_skill","ts_ms_from_start":7000,"value":100}]}
                """);
            BattlePresentationCheck.Verify(timelineReport, new(temporary.FullName), temporary.FullName,
                Path.ChangeExtension(output, ".timeline.json"), Check);
            File.WriteAllText(output, JsonSerializer.Serialize(new { passed = true, checks, native_windows = 0, boundary = "Actual page controls rendered offscreen; no foreground, keyboard, mouse, capture or hardware services." }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        catch (Exception error) { File.WriteAllText(output, JsonSerializer.Serialize(new { passed = false, checks, error = error.ToString() }, new JsonSerializerOptions { WriteIndented = true })); return 1; }
        finally { if (host is not null) host.Content = null; temporary.Delete(true); }
    }
}
