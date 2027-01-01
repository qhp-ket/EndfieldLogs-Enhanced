using System.Windows;
using System.Windows.Controls;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Services;
using EndfieldLogs.Runtime.Vision;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    private static void CheckHudControls(SettingsCodec codec, Action<string, bool> check,
        Action<FrameworkElement, string, double, double, int> layout, Action<FrameworkElement, string, double, double> save)
    {
        var modules = new[] { "ultimate", "special_resource", "buff_duration", "combo_skill", "damage", "uid_mask" };
        var entries = modules.Select(key => SettingsCodec.NewBuiltin(key, enabled: false) with { Id = key }).ToArray();
        SettingsStore settings = new(codec.Decode(TraceData.Make()) with { Overlays = entries }, codec);
        using var manager = new OverlayManager(settings, message => throw new InvalidOperationException(message));
        var page = new OverlaysPage(settings, manager, message => throw new InvalidOperationException(message), () => { });
        layout(page, "dark", 940, 720, 100);
        var add = Descendants<Button>(page).Single(b => b.ContextMenu != null && b.ContextMenu.Items.Count == modules.Length);
        check("hud_menu_has_six_window_types", add.ContextMenu!.Items.Cast<MenuItem>().Select(item => item.Header)
            .SequenceEqual(["伤害统计", "连携 CD", "终结技充能", "特殊资源", "BUFF 监控", "UID 遮挡"]));
        var list = Descendants<ListBox>(page).First();
        for (var i = 0; i < modules.Length; i++)
        {
            list.SelectedIndex = i;
            layout(page, "dark", 940, 720, 100);
            var frame = Descendants<CheckBox>(page).SingleOrDefault(x => x.Content as string == "无边框");
            if (modules[i] is "damage" or "uid_mask")
            {
                check(modules[i] + "_no_frame_setting", frame == null);
                var live = Descendants<Button>(page).SingleOrDefault(b => b.Content as string == "返回实时");
                if (modules[i] == "damage")
                {
                    manager.ReturnLiveRequested += manager.ReturnLive;
                    check("damage_source_live", live?.Visibility == Visibility.Collapsed &&
                        Descendants<TextBlock>(page).Any(t => t.Text == "实时日志"));
                    manager.ShowHistory(TraceData.Make(), "已选战斗");
                    check("damage_source_history", live?.Visibility == Visibility.Visible &&
                        Descendants<TextBlock>(page).Any(t => t.Text == "历史记录" && t.ToolTip as string == "已选战斗"));
                    layout(page, "dark", 940, 720, 100);
                    save(page, "hud-damage-history", 940, 720);
                    live!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    check("damage_source_return_live", !manager.Feed.Historical && live.Visibility == Visibility.Collapsed);
                }
                else
                {
                    check("mask_has_no_damage_source", live == null);
                    check("mask_fixed_black_rectangle",
                        !Descendants<CheckBox>(page).Any(c => c.Content is "隐藏关闭按钮" or "隐藏标题栏") &&
                        !Descendants<Slider>(page).Any() && !Descendants<ComboBox>(page).Any() &&
                        Descendants<CheckBox>(page).Any(c => c.Content is "鼠标穿透"));
                    save(page, "hud-uid_mask", 940, 720);
                }
                continue;
            }
            check(modules[i] + "_borderless_by_default", frame?.IsChecked == true);
            if (modules[i] == "combo_skill")
            {
                var labels = Descendants<TextBlock>(page).Select(text => text.Text).ToArray();
                check("combo_layout_without_art_style", labels.Contains("布局") && !labels.Contains("美术风格"));
            }
            save(page, "hud-" + modules[i], 940, 720);
            if (modules[i] == "buff_duration")
            {
                var title = Descendants<CheckBox>(page).Single(x => x.Content as string == "隐藏标题栏");
                var scope = Descendants<ComboBox>(page).Single(x => x.Items.OfType<ComboBoxItem>()
                    .Any(item => item.Content as string == "主控生效"));
                check("hud_buff_title_default", title.IsChecked == true);
                check("hud_buff_scope_default", scope.SelectedItem is ComboBoxItem { Content: "主控生效" });
                CheckBox Find(string text) => Descendants<CheckBox>(page).Single(x => x.Content as string == text);
                var wolf = Find("狼之绯-狼血");
                var attachments = Find("附着");
                var anomalies = Find("异常");
                var modifiers = Find("增减益");
                var position = Find("3 号位");
                bool Hidden(string label) => ((FrameworkElement)((FrameworkElement)Find(label).Parent).Parent).Visibility == Visibility.Collapsed;
                void Expand(string label) => Descendants<Button>(page).Single(x =>
                    System.Windows.Automation.AutomationProperties.GetName(x) == label + "筛选选项")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var allyLabel = Descendants<TextBlock>(page).Single(x => x.Text == "我方");
                var enemyLabel = Descendants<TextBlock>(page).Single(x => x.Text == "敌方");
                check("buff_filters_aligned", Math.Abs(allyLabel.TranslatePoint(new(), page).X -
                    enemyLabel.TranslatePoint(new(), page).X) <= 1 && scope.TranslatePoint(new(0, scope.ActualHeight), page).Y <
                    enemyLabel.TranslatePoint(new(), page).Y);
                check("buff_filter_defaults", wolf.IsChecked == true && attachments.IsChecked == false &&
                    anomalies.IsChecked == true && modifiers.IsChecked == true &&
                    Hidden("灼热") && Hidden("碎甲") && Hidden("来自我方") &&
                    ((Panel)position.Parent).Visibility == Visibility.Collapsed);
                Expand("异常");
                Find("燃烧").IsChecked = true;
                scope.SelectedIndex = 2;
                position.IsChecked = true;
                wolf.IsChecked = false;
                attachments.IsChecked = true;
                Expand("附着");
                Expand("增减益");
                layout(page, "dark", 940, 720, 100);
                save(page, "buff-monitor-slots", 940, 720);
                layout(page, "dark", 840, 720, 115);
                var firstSlot = Find("1 号位").TranslatePoint(new(), page);
                check("buff_slot_stays_with_ally_filter", firstSlot.Y > scope.TranslatePoint(new(), page).Y &&
                    firstSlot.X > scope.TranslatePoint(new(), page).X &&
                    position.TranslatePoint(new(), page).Y < enemyLabel.TranslatePoint(new(), page).Y &&
                    Find("灼热").TranslatePoint(new(), page).X > attachments.TranslatePoint(new(), page).X);
                save(page, "buff-monitor-compact", 840, 720);
                layout(page, "dark", 940, 720, 100);
                check("buff_groups_expanded", !Hidden("灼热") && !Hidden("碎甲") && !Hidden("来自我方"));
                attachments.IsChecked = false;
                anomalies.IsChecked = false;
                modifiers.IsChecked = false;
                var filters = codec.Load().Overlays.Single(e => e.SourceValue == "buff_duration").TemplateSettings;
                check("buff_filter_persist", ((Panel)position.Parent).Visibility == Visibility.Visible &&
                    TraceData.Text(filters.Get("scope")) == "slot" && TraceData.Text(filters.Get("wolf_blood")) == "off" &&
                    filters.Get("enemy_groups") is EndfieldLogs.Core.Compatibility.EvidenceArray { Items.Count: 0 } &&
                    SettingsData.Strings(filters.Get("enemy_abnormalities")).SequenceEqual(["fracture", "conduct", "corrosion", "burning"]) &&
                    SettingsData.Strings(filters.Get("slots")).SequenceEqual(["1", "3"]));
                title.IsChecked = false; scope.SelectedIndex = 3; frame!.IsChecked = false;
                check("buff_slots_hide", ((Panel)position.Parent).Visibility == Visibility.Collapsed);
                var saved = settings.Current.Overlays.Single(e => e.SourceValue == "buff_duration");
                check("hud_frame_store", !saved.Borderless &&
                    settings.Current.Overlays.Where(e => e.Borderless).Select(e => e.SourceValue)
                        .SequenceEqual(["ultimate", "special_resource", "combo_skill"]));
                check("hud_scope_and_title_store", !saved.HideTitleBar && saved.TemplateSettings.Get("scope")
                    is EndfieldLogs.Core.Compatibility.EvidenceText { Value: "all" });
                check("hud_scope_title_isolation", settings.Current.Overlays.All(e => e.HideTitleBar == (e.SourceValue is not ("damage" or "buff_duration"))));
            }
        }
        list.SelectedIndex = 0;
        layout(page, "light", 520, 720, 150);
        save(page, "hud-narrow", 520, 720);
        check("hud_settings_no_capture_or_windows", manager.Windows.Count == 0);
        foreach (var mode in new[] { "light", "dark" })
        {
            var store = new SettingsStore(settings.Current with { ThemeMode = mode }, codec);
            var service = new VisionService(() => throw new InvalidOperationException("Unexpected image capture"), "disabled");
            var controller = new IndependentServiceController(new Recorder(), service, _ => { }, store, "");
            try
            {
                var dialog = new VisionSettingsWindow(controller, store);
                var content = (FrameworkElement)dialog.Content;
                content.Measure(new(920, 600)); content.Arrange(new(0, 0, 920, 600)); content.UpdateLayout();
                var tabs = Descendants<TabControl>(content).Single();
                tabs.SelectedIndex = 1;
                content.Measure(new(920, 600)); content.Arrange(new(0, 0, 920, 600)); content.UpdateLayout();
                var panel = Descendants<VisionSquadPanel>(content).Single();
                var choices = Descendants<ComboBox>(panel);
                choices[0].SelectedValue = "chr_0016_laevat";
                choices[1].SelectedIndex = 5;
                choices[2].SelectedValue = "chr_0036_jsspsi";
                choices[4].SelectedValue = "chr_0017_yvonne";
                content.UpdateLayout();
                var saved = codec.Decode(codec.Encode(store.Current with { VisionSettings = dialog.Value }));
                var members = VisionConfiguration.Normalize(saved.VisionSettings).ManualMembers;
                check(mode + "_hud_manual_slots", choices.Length == 8 && members.Count == 3 && members[0].Potential == 4 &&
                    choices[1].IsEnabled && choices[3].IsEnabled && members[1].Slot == 1 && members[1].Potential is null &&
                    !choices[5].IsEnabled && !choices[7].IsEnabled && !service.Running);
                check(mode + "_hud_cost_preview", Descendants<TextBlock>(panel).Any(t => t.Text == "满充能 255"));
                layout(page, mode, 940, 720, 100);
                save(content, mode + "-hud-squad", 920, 600);
                check(mode + "_hud_unshown", PresentationSource.FromVisual(dialog) == null);
                dialog.Close();
            }
            finally { controller.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        }
    }
}
