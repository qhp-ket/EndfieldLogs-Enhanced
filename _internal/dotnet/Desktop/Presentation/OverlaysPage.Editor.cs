using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class OverlaysPage
{
    private readonly HashSet<(string Id, string Group)> expanded = [];
    private TextBlock? damageSource, appearanceInfo, placementInfo;
    private Button? returnLive;

    private void BuildFields(OverlaySettings? entry)
    {
        damageSource = appearanceInfo = placementInfo = null;
        returnLive = null;
        fields.Children.Clear();
        editorHeader.Children.Clear();
        if (entry is null)
        {
            editorHeader.Children.Add(Ui.Text("悬浮窗配置", 15));
            fields.Children.Add(Ui.Text("请添加浮窗，或导入自定义皮肤。"));
            return;
        }
        BuildHeader(entry);
        var form = new Form();
        var appearance = new Form();
        var chrome = new WrapPanel();
        var mask = false;
        try
        {
            var skin = NativeSkins.For(entry, settings.Context);
            mask = skin.UidOnly;
            if (skin.HasDamage)
            {
                SourceRow(form);
                var attribution = Toggle("附着资源贡献", entry.ResourceAttribution,
                    value => Change(entry.Id, current => current with { ResourceAttribution = value }));
                attribution.ToolTip = AttributionHints.Overlay(AttributionHints.Resource);
                var support = Toggle("直伤归因贡献", entry.SupportAttribution,
                    value => Change(entry.Id, current => current with { SupportAttribution = value }));
                support.ToolTip = AttributionHints.Overlay(AttributionHints.Direct);
                var self = Toggle("自拐视为拐", entry.SelfAttribution,
                    value => Change(entry.Id, current => current with { SelfAttribution = value }));
                self.ToolTip = AttributionHints.Overlay(AttributionHints.Self);
                form.Row("实验性算法", new WrapPanel { Children = { attribution, support, self } });
            }
            if (!mask)
            {
                SkinFields(entry, skin, form, appearance, chrome);
                chrome.Children.Add(Toggle("隐藏标题栏", entry.HideTitleBar,
                    value => Change(entry.Id, current => current with { HideTitleBar = value })));
            }
            if (skin.SupportsBorderless)
                chrome.Children.Add(Toggle("无边框", entry.Borderless, value => Change(entry.Id, current => current with { Borderless = value })));
        }
        catch (Exception error) { form.Row("皮肤", Ui.Text(error.Message)); }
        if (entry.SourceType == "file")
        {
            var reload = Ui.Button("重新加载皮肤", () => Guard(() => { manager.Sync(); ShowSelection(false); }));
            reload.ToolTip = entry.SourceValue;
            form.Row("自定义皮肤", reload);
        }
        if (chrome.Children.Count > 0) form.Row("外观", chrome);
        WrapPanel mouse = new();
        mouse.Children.Add(Toggle("锁定位置与大小", entry.Locked, value => Change(entry.Id, current => current with { Locked = value })));
        mouse.Children.Add(Toggle("鼠标穿透", entry.ClickThrough, value => Change(entry.Id, current => current with { ClickThrough = value })));
        form.Row("鼠标", mouse);
        fields.Children.Add(form);

        var global = settings.Current;
        if (global.ClickThroughAllOverlays || global.LockAllOverlays || !mask && global.HideAllOverlayTitles)
        {
            var hint = Ui.Text("全局设置优先，取消上方勾选后恢复各窗设置。", 12);
            hint.Opacity = .75;
            fields.Children.Add(hint);
        }
        if (!mask)
        {
            var title = appearance.Children.Count > 0 ? "头像、字体与透明度" : "字体与透明度";
            appearance.Row("字体大小", Slider("字体大小", entry.FontScale * 100, 50, 300,
                value => Change(entry.Id, current => current with { FontScale = value / 100 })));
            OpacityRow(appearance, entry);
            appearanceInfo = Details(entry.Id, title, appearance);
        }
        var reset = Ui.Button("重置布局", () => Change(entry.Id, current => current with
        {
            Geometry = null, Scale = 1, FontScale = 1,
            TemplateSettings = new(current.TemplateSettings.Fields.Where(pair =>
                pair.Key is not ("_damage_window_scale" or "_combo_window_scale" or "_native_window_scale")).ToDictionary())
        }, true));
        reset.Margin = new(8, 0, 0, 0);
        reset.ToolTip = mask ? "恢复默认位置和窗口大小。" : "恢复默认位置、窗口缩放和字体大小。";
        DockPanel position = new();
        DockPanel.SetDock(reset, Dock.Right);
        position.Children.Add(reset);
        var hintText = Ui.Text("拖动浮窗移动，拖动边缘等比例缩放。");
        hintText.VerticalAlignment = VerticalAlignment.Center;
        position.Children.Add(hintText);
        placementInfo = Details(entry.Id, "位置与大小", position);
        UpdateSummary();
    }

    private void BuildHeader(OverlaySettings entry)
    {
        var visible = Toggle("显示浮窗", !entry.Hidden, value => Change(entry.Id, current => current with { Hidden = !value }));
        void SetAvailable(bool enabled)
        {
            visible.IsEnabled = enabled;
            visible.Opacity = enabled ? 1 : .48;
            visible.ToolTip = enabled ? "取消后仍保留窗口与绘制，供 OBS 继续采集。" : "启用浮窗后可调整桌面显示。";
        }
        SetAvailable(entry.Enabled);
        visible.Margin = new(0, 4, 4, 4);
        ToolTipService.SetShowOnDisabled(visible, true);
        var enable = Toggle("启用", entry.Enabled, value =>
        {
            Change(entry.Id, current => current with { Enabled = value });
            SetAvailable(value);
        });
        var state = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Children = { enable, visible } };
        DockPanel.SetDock(state, Dock.Right);
        editorHeader.Children.Add(state);

        var name = Ui.Text(entry.Name, 15);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.FontWeight = FontWeights.SemiBold;
        name.Margin = new(0, 0, 6, 0);
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.ToolTip = entry.Name;
        TextBox edit = new() { MaxLength = 160, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed, Margin = new(0, 0, 12, 0) };
        AutomationProperties.SetName(edit, "浮窗名称");
        DockPanel caption = new() { HorizontalAlignment = HorizontalAlignment.Left };
        void BeginEdit()
        {
            edit.Text = name.Text;
            caption.Visibility = Visibility.Collapsed;
            edit.Visibility = Visibility.Visible;
            edit.Focus();
            edit.SelectAll();
        }
        void FinishEdit(bool save)
        {
            if (edit.Visibility != Visibility.Visible) return;
            var text = edit.Text.Trim();
            edit.Visibility = Visibility.Collapsed;
            caption.Visibility = Visibility.Visible;
            if (!save || text.Length == 0 || text == name.Text) return;
            Change(entry.Id, current => current with { Name = text });
            name.ToolTip = name.Text = text;
        }
        var rename = Ui.Button("重命名浮窗", BeginEdit);
        Ui.EditIcon(rename);
        rename.ToolTip = "重命名浮窗";
        rename.Margin = new(0, 0, 8, 0);
        DockPanel.SetDock(rename, Dock.Right);
        caption.Children.Add(rename);
        caption.Children.Add(name);
        edit.LostKeyboardFocus += (_, _) => FinishEdit(true);
        edit.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            FinishEdit(e.Key == Key.Enter);
            rename.Focus();
        };
        editorHeader.Children.Add(new Grid { Children = { caption, edit } });
    }

    private void SourceRow(Form form)
    {
        damageSource = Ui.Text("");
        damageSource.VerticalAlignment = VerticalAlignment.Center;
        damageSource.Margin = new(0, 0, 12, 0);
        returnLive = Ui.Button("返回实时", manager.RequestLive);
        returnLive.Margin = new(0);
        returnLive.ToolTip = "将全部伤害浮窗切回实时日志，保留战斗列表的选择。";
        form.Row("数据来源", new WrapPanel { Children = { damageSource, returnLive } });
        UpdateDamageSource();
    }

    private void UpdateDamageSource()
    {
        if (damageSource == null || returnLive == null) return;
        var (history, _, mode, label) = DamageOverlay.Source(manager.Feed.Damage);
        damageSource.Text = mode;
        damageSource.ToolTip = label.Length > 0 ? label : null;
        returnLive.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpacityRow(Form form, OverlaySettings entry) =>
        form.Row("不透明度", Slider("不透明度", entry.Opacity * 100, 10, 100,
            value => Change(entry.Id, current => current with { Opacity = value / 100 })));

    private TextBlock Details(string id, string title, FrameworkElement content)
    {
        var label = Ui.Text(title);
        label.FontWeight = FontWeights.SemiBold;
        label.Margin = new(0, 0, 14, 0);
        var summary = Ui.Text("");
        summary.Margin = new(0);
        summary.TextWrapping = TextWrapping.NoWrap;
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        summary.TextAlignment = TextAlignment.Right;
        summary.Opacity = .72;
        var key = (id, title);
        Expander section = new() { Header = new ActionRow(label, summary), Content = content, IsExpanded = expanded.Contains(key) };
        section.SetResourceReference(StyleProperty, "DetailsSection");
        AutomationProperties.SetName(section, title);
        section.Expanded += (_, _) => expanded.Add(key);
        section.Collapsed += (_, _) => expanded.Remove(key);
        fields.Children.Add(section);
        return summary;
    }

    private void UpdateSummary()
    {
        var entry = settings.Current.Overlays.FirstOrDefault(row => row.Id == entries.SelectedId);
        if (entry == null || placementInfo == null) return;
        var geometry = manager.Windows.TryGetValue(entry.Id, out var window)
            ? new OverlayGeometry((int)window.Left, (int)window.Top, (int)window.Width, (int)window.Height) : entry.Geometry;
        placementInfo.Text = geometry is null ? "默认位置 · 自动适配" : $"X {geometry.X} · Y {geometry.Y}    {geometry.Width} × {geometry.Height}";
        placementInfo.ToolTip = placementInfo.Text;
        if (appearanceInfo != null)
        {
            appearanceInfo.Text = $"字体 {entry.FontScale:P0} · 不透明度 {entry.Opacity:P0}";
            appearanceInfo.ToolTip = appearanceInfo.Text;
        }
    }
}
