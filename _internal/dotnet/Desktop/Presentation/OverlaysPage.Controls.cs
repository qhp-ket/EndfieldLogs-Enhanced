using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class OverlaysPage
{
    private sealed class Form : Grid
    {
        private bool stacked;

        internal Form()
        {
            ColumnDefinitions.Add(new() { Width = GridLength.Auto, MinWidth = 108, MaxWidth = 150 });
            ColumnDefinitions.Add(new());
            Margin = new(5, 0, 5, 6);
        }

        internal void Row(string label, FrameworkElement control)
        {
            var row = RowDefinitions.Count;
            RowDefinitions.Add(new() { Height = GridLength.Auto, MinHeight = 38 });
            RowDefinitions.Add(new() { Height = GridLength.Auto });
            var caption = Ui.Text(label);
            caption.VerticalAlignment = VerticalAlignment.Center;
            caption.Margin = new(0, 6, 16, 6);
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new(0, 4, 0, 4);
            SetRow(caption, row); SetRow(control, row); SetColumn(control, 1);
            Children.Add(caption); Children.Add(control);
        }

        protected override Size MeasureOverride(Size available)
        {
            // Leave enough space for an avatar checkbox, a usable track and the numeric value.
            var narrow = available.Width < Math.Max(330, 18 * (double)GetValue(TextBlock.FontSizeProperty));
            if (narrow != stacked)
            {
                stacked = narrow;
                for (var i = 0; i < Children.Count; i += 2)
                {
                    var label = (TextBlock)Children[i];
                    var control = (FrameworkElement)Children[i + 1];
                    SetColumnSpan(label, stacked ? 2 : 1);
                    SetRow(control, stacked ? i + 1 : i);
                    SetColumn(control, stacked ? 0 : 1);
                    SetColumnSpan(control, stacked ? 2 : 1);
                    label.Margin = stacked ? new(0, 8, 0, 1) : new(0, 6, 16, 6);
                    label.FontWeight = stacked ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
            return base.MeasureOverride(available);
        }
    }

    private static CheckBox Toggle(string label, bool value, Action<bool> change)
    {
        CheckBox box = new() { Content = label, IsChecked = value, Margin = new(0, 3, 19, 3), VerticalAlignment = VerticalAlignment.Center };
        box.ToolTip = label switch
        {
            "全部锁定位置与大小" or "锁定位置与大小" => "禁止拖动、缩放和点击关闭，仍可悬停查看详情。",
            "全部鼠标穿透" or "鼠标穿透" => "鼠标操作交给下方窗口，浮窗不响应点击或悬停。",
            "无边框" => "隐藏窗口外框，保留卡片、进度条和边缘缩放操作。",
            "全部隐藏标题栏" or "隐藏标题栏" => "收起顶部信息和关闭按钮，保留内容区。可在此页隐藏或恢复浮窗。",
            _ => null,
        };
        box.Checked += (_, _) => change(true);
        box.Unchecked += (_, _) => change(false);
        return box;
    }

    private static DockPanel Slider(string label, double value, double min, double max, Action<double> change, string unit = "%")
    {
        DockPanel line = new();
        var caption = Ui.Text($"{value:0}{unit}");
        caption.MinWidth = 54;
        caption.Margin = new(10, 0, 0, 0);
        caption.TextAlignment = TextAlignment.Right;
        caption.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(caption, Dock.Right);
        line.Children.Add(caption);
        Slider control = new() { Minimum = min, Maximum = max, Value = value, TickFrequency = 1,
            IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(control, label);
        var committed = control.Value;
        void Commit()
        {
            if (control.Value == committed) return;
            committed = control.Value;
            change(committed);
        }
        control.ValueChanged += (_, _) => caption.Text = $"{control.Value:0}{unit}";
        control.PreviewMouseLeftButtonUp += (_, _) => Commit();
        control.KeyUp += (_, _) => Commit();
        control.LostKeyboardFocus += (_, _) => Commit();
        line.Children.Add(control);
        return line;
    }

    // The six built-ins use a compact arrangement. Imported declarations keep their original
    // labels, order and allowed choices, including aliases for module settings.
    private void SkinFields(OverlaySettings entry, NativeSkin skin, Form form, Form appearance, WrapPanel chrome)
    {
        var values = NativeSkins.Values(entry, skin);
        var builtin = entry.SourceType == "builtin";
        void Save(string key, EvidenceValue value) => Change(entry.Id, current => NativeSkins.WithValue(current, skin, key, value));
        foreach (var declaration in skin.Settings)
        {
            var key = EvidenceView.Text(declaration.Get("key"));
            var label = EvidenceView.Text(declaration.Get("label"), key);
            var kind = EvidenceView.Text(declaration.Get("type"));
            if (builtin && key is "show_character_avatars" or "avatar_size_percent") continue;
            if (kind == "slider")
            {
                var target = builtin && key is "portrait_size" or "number_size" ? appearance : form;
                target.Row(label, Scale(declaration, key, label));
                continue;
            }
            if (kind == "multiselect")
            {
                WrapPanel options = new();
                foreach (var option in EvidenceView.Rows(declaration.Get("options")))
                {
                    var optionValue = option.Get("value");
                    var active = values.Get(key) is EvidenceArray array && array.Items.Any(value => EvidenceJson.PythonEquals(value, optionValue));
                    options.Children.Add(Toggle(EvidenceView.Text(option.Get("label"), EvidenceView.Text(optionValue)), active,
                        on => Change(entry.Id, current =>
                        {
                            var saved = NativeSkins.Values(current, skin).Get(key) as EvidenceArray;
                            var next = saved?.Items.Where(value => !EvidenceJson.PythonEquals(value, optionValue)).ToList() ?? [];
                            if (on) next.Add(optionValue);
                            return NativeSkins.WithValue(current, skin, key, new EvidenceArray(next));
                        })));
                }
                form.Row(label, options);
                continue;
            }
            ComboBox select = new() { MinHeight = 32, MinWidth = 146, MaxWidth = 308,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(select, label);
            if (key == "scope" && entry.SourceValue == "buff_duration")
                select.ToolTip = "全队要求同一效果覆盖当前队伍。主控只显示当前操作干员身上的效果，包含全队效果。";
            foreach (var option in EvidenceView.Rows(declaration.Get("options")))
            {
                var text = EvidenceView.Text(option.Get("label"), EvidenceView.Text(option.Get("value")));
                select.Items.Add(new ComboBoxItem { Content = text, Tag = option.Get("value"), ToolTip = text });
            }
            select.SelectedItem = select.Items.Cast<ComboBoxItem>().FirstOrDefault(item =>
                EvidenceJson.PythonEquals((EvidenceValue)item.Tag, values.Get(key)));
            select.SelectionChanged += (_, _) =>
            {
                if (select.SelectedItem is ComboBoxItem { Tag: EvidenceValue selected }) Save(key, selected);
            };
            if (builtin && key == "theme")
            {
                select.Margin = new(0, 3, 20, 3);
                chrome.Children.Add(select);
            }
            else form.Row(label, select);
        }

        if (builtin && skin.Settings.FirstOrDefault(d => EvidenceView.Text(d.Get("key")) == "avatar_size_percent") is { } size)
        {
            var scale = Scale(size, "avatar_size_percent", "头像大小");
            scale.IsEnabled = values.Get("show_character_avatars") is EvidenceText { Value: "on" };
            scale.Opacity = scale.IsEnabled ? 1 : .45;
            var show = Toggle("显示", scale.IsEnabled, on =>
            {
                Save("show_character_avatars", new EvidenceText(on ? "on" : "off"));
                scale.IsEnabled = on;
                scale.Opacity = on ? 1 : .45;
            });
            AutomationProperties.SetName(show, "显示角色头像");
            form.Row("角色头像", new DockPanel { Children = { show, scale } });
        }

        DockPanel Scale(EvidenceObject declaration, string key, string label) =>
            Slider(label, EvidenceView.Number(values.Get(key)) ?? 100, EvidenceView.Number(declaration.Get("min")) ?? 0,
                EvidenceView.Number(declaration.Get("max")) ?? 100, value => Save(key, new EvidenceInteger((int)value)),
                key switch { "max_rows" => " 条", "portrait_size" or "slot_gap" or "bar_height" or "bar_width" or "segment_width" or "number_size" => " px", _ => "%" });
    }
}
