using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    private static void CheckOverlayEditor(SettingsCodec codec, Action<string, bool> check,
        Action<FrameworkElement, string, double, double, int> layout, Action<FrameworkElement, string, double, double> save)
    {
        var builtins = SettingsCodec.DefaultOverlays().Where(row => !row.ResourceAttribution)
            .Select(row => row with { Enabled = false, Id = row.SourceValue }).ToArray();
        var skinPath = Path.Combine(codec.Context.ApplicationRoot, "custom-skin.json");
        File.WriteAllText(skinPath, """
            {"schema_version":2,"name":"组合皮肤","layout":{"direction":"vertical"},"modules":[
              {"type":"damage","setting_bindings":{"avatar_size_percent":"portrait"}},{"type":"combo_skill"}],
              "settings":[{"key":"portrait","label":"自定义头像","type":"slider","min":60,"max":210,"default":130}]}
            """);
        var custom = new OverlaySettings { Id = "custom", Name = "组合皮肤" + new string('甲', 110),
            Enabled = false, SourceType = "file", SourceValue = skinPath };
        var store = new SettingsStore(codec.Decode(TraceData.Make()) with { Overlays = [..builtins, custom] }, codec);
        using var manager = new OverlayManager(store, message => throw new InvalidOperationException(message));
        var page = new OverlaysPage(store, manager, message => throw new InvalidOperationException(message), () => { });
        void Frame() => layout(page, "dark", 940, 720, 115);
        Frame();
        var list = Descendants<OverlayOrderList>(page).Single();
        var listHeight = list.ActualHeight;
        Button ButtonNamed(string name) => Descendants<Button>(page).Single(b => Equals(b.Content, name));
        CheckBox ToggleNamed(string name) => Descendants<CheckBox>(page).Single(c => Equals(c.Content, name));
        void Click(string name) => ButtonNamed(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var ids = store.Current.Overlays.Select(item => item.Id).ToList();
        void Select(string id) { list.SelectedIndex = ids.IndexOf(id); Frame(); }
        void SetSlider(string name, double value)
        {
            var bar = Descendants<Slider>(page).Single(control => AutomationProperties.GetName(control) == name);
            bar.Value = value;
            bar.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, bar, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        }
        check("overlay_sort_actions", listHeight > 0 && Descendants<Button>(page).All(b => b.Content is not ("上移" or "下移")) &&
            ButtonNamed("移除选中浮窗").ContentTemplate != null);
        var reset = ButtonNamed("重置为默认");
        var remove = ButtonNamed("移除选中浮窗");
        var resetPosition = reset.TranslatePoint(new(), page);
        var removePosition = remove.TranslatePoint(new(), page);
        check("overlay_reset_icon_next_to_delete", reset.ContentTemplate != null &&
            AutomationProperties.GetName(reset) == "重置为默认" && resetPosition.X + reset.ActualWidth < removePosition.X &&
            Math.Abs(resetPosition.Y - removePosition.Y) < 1);
        Click("重置为默认");
        Frame();
        manager.ToggleVisible(); // A refresh of the same selection must not dismiss a pending confirmation.
        Frame();
        check("overlay_reset_requires_confirmation", ButtonNamed("确认重置").ActualWidth > 0 &&
            ButtonNamed("确认重置").TranslatePoint(new(), page).Y < list.TranslatePoint(new(), page).Y &&
            store.Current.Overlays.Select(item => item.Id).SequenceEqual(ids));
        save(page, "overlay-reset", 940, 720);
        Click("取消");
        Frame();
        check("overlay_reset_cancel_preserves_custom", store.Current.Overlays.Last().Id == custom.Id &&
            Math.Abs(list.ActualHeight - listHeight) < 1 && File.Exists(skinPath));
        foreach (var row in builtins)
        {
            Select(row.Id);
            var sections = Descendants<Expander>(page);
            check("overlay_" + row.Id + "_folded", sections.Length == (row.Id == "uid_mask" ? 1 : 2) &&
                sections.All(s => !s.IsExpanded) && Math.Abs(list.ActualHeight - listHeight) < 1);
            foreach (var section in sections) section.IsExpanded = true;
            Frame();
            var controls = Descendants<Slider>(page).Select(AutomationProperties.GetName)
                .Concat(Descendants<ComboBox>(page).Select(AutomationProperties.GetName))
                .Concat(Descendants<CheckBox>(page).Select(box => box.Content as string)).ToHashSet();
            var declarations = NativeSkins.Builtin(row.SourceValue).Settings;
            check("overlay_" + row.Id + "_controls", declarations.All(declaration =>
                EvidenceView.Text(declaration.Get("type")) == "multiselect" ||
                EvidenceView.Text(declaration.Get("key")) == "show_character_avatars" ||
                controls.Contains(EvidenceView.Text(declaration.Get("label")))) &&
                controls.Contains("不透明度") == (row.Id != "uid_mask") && controls.Contains("字体大小") == (row.Id != "uid_mask") &&
                Math.Abs(list.ActualHeight - listHeight) < 1);
            if (row.Id != "uid_mask")
                check("overlay_" + row.Id + "_default_opacity", Descendants<Slider>(page).Single(control =>
                    AutomationProperties.GetName(control) == "不透明度").Value == 80);
            if (row.Id == "ultimate") save(page, "hud-ultimate-open", 940, 720);
        }
        Select("damage");
        check("overlay_remember_open_groups", Descendants<Expander>(page).All(section => section.IsExpanded));
        ToggleNamed("附着资源贡献").IsChecked = true;
        check("overlay_experimental_entry_is_independent", codec.Load().Overlays.Single(e => e.Id == "damage").ResourceAttribution &&
            !codec.Load().Overlays.Single(e => e.Id == "custom").ResourceAttribution);
        ToggleNamed("显示").IsChecked = false;
        SetSlider("字体大小", 142);
        SetSlider("不透明度", 0);
        check("overlay_opacity_minimum_roundtrips", store.Current.Overlays[0].Opacity == codec.Load().Overlays[0].Opacity);
        SetSlider("不透明度", 73);
        check("overlay_avatar_off_disables_only_size", Descendants<Slider>(page).Single(control =>
            AutomationProperties.GetName(control) == "头像大小").IsEnabled == false);
        Select("custom");
        check("overlay_combination_has_separate_attribution", ToggleNamed("附着资源贡献").IsChecked == false);
        check("overlay_custom_skin_visible", ButtonNamed("重新加载皮肤").IsEnabled &&
            Descendants<TextBlock>(page).Any(t => t.Text == "实时日志") && !Descendants<Expander>(page).Any(section => section.IsExpanded));
        SetSlider("自定义头像", 175);
        Select("damage");
        var reread = codec.Load().Overlays;
        check("overlay_settings_by_id", reread[0].FontScale == 1.42 && reread[0].Opacity == .73 &&
            reread[0].TemplateSettings.Get("show_character_avatars") is EvidenceText { Value: "off" } &&
            EvidenceView.Number(reread[^1].TemplateSettings.Get("portrait")) == 175);
        Click("重置布局");
        Frame();
        check("overlay_reset_keeps_options", store.Current.Overlays[0] is { FontScale: 1, Opacity: .73, Geometry: null } &&
            Descendants<Expander>(page).All(section => section.IsExpanded));

        Point Edge(int at, bool bottom)
        {
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(at);
            return item.TranslatePoint(new(18, bottom ? item.ActualHeight - 2 : 2), list);
        }
        void Drop(Point point)
        {
            list.BeginDrag(Edge(list.SelectedIndex, false));
            list.DragTo(point);
            list.EndDrag(point);
            Frame();
        }
        static Cursor? Query(UIElement target)
        {
            var args = new QueryCursorEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.QueryCursorEvent };
            target.RaiseEvent(args);
            return args.Handled ? args.Cursor : Cursors.Arrow;
        }
        var first = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        var grip = Descendants<System.Windows.Shapes.Path>(first).Single();
        check("overlay_arrow_on_hover", Query(grip) == Cursors.Arrow &&
            Query(Descendants<TextBlock>(first).First()) == Cursors.Arrow && Query(list) == Cursors.Arrow);
        var start = Edge(0, false);
        list.BeginDrag(start);
        check("overlay_arrow_on_press", Query(list) == Cursors.Arrow && Query(grip) == Cursors.Arrow);
        list.DragTo(new(start.X, start.Y + 1));
        check("overlay_drag_threshold", Query(grip) == Cursors.Arrow && Descendants<ListBoxItem>(list).All(row => row.Tag == null));
        list.DragTo(Edge(3, true));
        Frame();
        var insert = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(3);
        var moving = Query(list);
        check("overlay_move_cursor_while_sorting", moving != null && moving != Cursors.Arrow &&
            moving != Cursors.Hand && moving != Cursors.SizeNS && Query(insert) == moving && Query(grip) == moving);
        check("overlay_drag_marker_without_save", Equals(insert.Tag, "after") &&
            ((Border)insert.Template.FindName("DropLine", insert)).Visibility == Visibility.Visible &&
            codec.Load().Overlays.Select(item => item.Id).SequenceEqual(ids));
        list.EndDrag(new(10, listHeight + 2));
        check("overlay_arrow_restored_on_cancel", Query(grip) == Cursors.Arrow && Query(list) == Cursors.Arrow);
        check("overlay_drag_release_outside", insert.Tag == null && list.SelectedIndex == 0);
        Drop(Edge(ids.Count - 1, true));
        check("overlay_arrow_restored_after_move", Query((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex)) == Cursors.Arrow);
        ids.RemoveAt(0); ids.Add("damage");
        check("overlay_drag_end", list.SelectedId == "damage" && codec.Load().Overlays.Select(item => item.Id).SequenceEqual(ids));
        Drop(Edge(1, false));
        ids.RemoveAt(ids.Count - 1); ids.Insert(1, "damage");
        Drop(new(-1, 5));
        check("overlay_drag_up_and_cancel", list.SelectedIndex == 1 && list.SelectedId == "damage" &&
            codec.Load().Overlays.Select(item => item.Id).SequenceEqual(ids) && Descendants<Expander>(page).All(section => section.IsExpanded));
        Click("重命名浮窗");
        var name = Descendants<TextBox>(page).Single();
        name.Text = "第二套伤害统计";
        name.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, name, null)
            { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        Frame();
        check("overlay_rename_after_sort", list.SelectedId == "damage" && codec.Load().Overlays[1].Name == "第二套伤害统计" &&
            Descendants<TextBlock>(list).Any(text => text.Text == "第二套伤害统计"));
        layout(page, "dark", 940, 476, 115);
        var pane = Descendants<ScrollViewer>(page).Single(view => view.Content is StackPanel);
        var before = list.TranslatePoint(new(), page);
        pane.ScrollToBottom();
        page.UpdateLayout();
        check("overlay_independent_scroll", pane.VerticalOffset > 0 && list.TranslatePoint(new(), page) == before &&
            Descendants<ScrollViewer>(page).First().VerticalOffset == 0);
        save(page, "hud-independent-scroll", 940, 476);
        layout(page, "light", 480, 620, 160);
        var scroll = Descendants<ScrollViewer>(page).First();
        var listScroll = Descendants<ScrollViewer>(list).Single();
        check("overlay_narrow_list_scrolls", scroll.ExtentWidth <= scroll.ViewportWidth + 1 &&
            listScroll.ScrollableHeight > 0 && list.ActualHeight <= 174);
        listScroll.ScrollToBottom();
        scroll.ScrollToTop();
        page.UpdateLayout();
        void WheelDown(UIElement target)
        {
            target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
            page.UpdateLayout();
        }
        WheelDown(listScroll);
        check("overlay_narrow_list_wheel_at_edge", scroll.VerticalOffset > 0);
        var offset = scroll.VerticalOffset;
        WheelDown(pane);
        check("overlay_narrow_editor_wheel", scroll.VerticalOffset > offset);
        scroll.ScrollToBottom();
        page.UpdateLayout();
        save(page, "hud-narrow-fields", 480, 620);
        Select("custom");
        Click("移除选中浮窗");
        Frame();
        check("overlay_delete_only_instance", File.Exists(skinPath) && list.SelectedId == ids[^2] &&
            codec.Load().Overlays.Select(item => item.Id).SequenceEqual(ids.SkipLast(1)));
        for (var count = list.Items.Count; count > 1; count--) Click("移除选中浮窗");
        Frame();
        check("overlay_single_item_arrow", Query((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0)) == Cursors.Arrow);
        Click("移除选中浮窗");
        Frame();
        check("overlay_empty_list", codec.Load().Overlays.Count == 0 && !ButtonNamed("移除选中浮窗").IsEnabled &&
            manager.Windows.Count == 0 && Descendants<TextBlock>(page).Any(t => t.Text.Contains("请添加浮窗")));
        Click("重置为默认");
        layout(page, "light", 480, 620, 160);
        check("overlay_reset_available_after_last_delete", reset.IsEnabled && ButtonNamed("确认重置").ActualHeight > 0 &&
            codec.Load().Overlays.Count == 0);
        Click("取消");

        // Show the editing state for six desktop-hidden windows without creating any actual overlays.
        store.Update(current => current with
        {
            Overlays = builtins.Select(row => row with { Enabled = true, Hidden = true, Theme = "endfield",
                Opacity = .8, Geometry = new(240, 320, 560, 400) }).ToArray()
        }, save: false);
        manager.ShowHistory(TraceData.Make(), "合成战斗");
        var hidden = new OverlaysPage(store, manager, message => throw new InvalidOperationException(message), () => { });
        foreach (var theme in new[] { "dark", "light" })
        {
            layout(hidden, theme, 920, 600, 115);
            var texts = Descendants<TextBlock>(hidden);
            check(theme + "_six_overlays_hidden", texts.Count(t => t.Text == "已隐藏") == 6 &&
                texts.Any(t => t.Text.Contains("560 × 400")) && texts.Any(t => t.Text.Contains("80")) &&
                Descendants<CheckBox>(hidden).Single(box => Equals(box.Content, "显示浮窗")) is { IsEnabled: true, IsChecked: false } &&
                Descendants<Button>(hidden).Single(b => Equals(b.Content, "返回实时")).Visibility == Visibility.Visible &&
                manager.Windows.Count == 0);
            save(hidden, theme + "-hud-hidden", 920, 600);
        }
        layout(hidden, "dark", 412, 490, 180);
        var narrow = Descendants<ScrollViewer>(hidden).First();
        narrow.ScrollToBottom();
        hidden.UpdateLayout();
        check("overlay_largest_font_available", narrow.ExtentWidth <= narrow.ViewportWidth + 1 &&
            Descendants<Slider>(hidden).Single(s => AutomationProperties.GetName(s) == "头像大小").ActualWidth >= 100 &&
            Descendants<Expander>(hidden).All(section => section.ActualWidth > 0));
        save(hidden, "hud-maximum-font", 412, 490);
    }
}
