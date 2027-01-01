using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class ResourceShareEditor : StackPanel
{
    private readonly Slider slider = new()
    {
        Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true,
        SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center,
        Margin = new(14, 0, 12, 0)
    };
    private readonly TextBox entry = new()
    {
        TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center,
        MinWidth = 60, MinHeight = 30, Padding = new(6, 3, 6, 3), MaxLength = 3
    };
    private readonly TextBlock hint = Ui.Text("", 12);
    private readonly Action changed;
    private readonly Func<int, string> description;
    private bool updating, dragging;
    internal int Percent { get; private set; }

    internal ResourceShareEditor(int initial, Action changed, string title, Func<int, string> description)
    {
        this.changed = changed;
        Margin = new(0, 4, 0, 6);
        this.description = description;
        AutomationProperties.SetName(slider, title);
        AutomationProperties.SetName(entry, title + "（百分比）");
        entry.ToolTip = "输入 0 到 100 的整数，默认 50。按回车或移开焦点保存。";
        DockPanel row = new();
        var label = Ui.Text(title);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new();
        row.Children.Add(label);
        var unit = Ui.Text("%");
        unit.VerticalAlignment = VerticalAlignment.Center;
        unit.Margin = new(5, 0, 0, 0);
        SetDockRight(unit);
        SetDockRight(entry);
        row.Children.Add(slider);
        Children.Add(row);
        void SetDockRight(UIElement item)
        {
            DockPanel.SetDock(item, Dock.Right);
            row.Children.Add(item);
        }
        Ui.SpaceLines(hint);
        hint.Opacity = .8;
        hint.Margin = new(0, 7, 0, 6);
        Children.Add(hint);
        Restore(initial);

        // Show intermediate values, but persist and refresh only once per drag or edit.
        slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => dragging = true), true);
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, args) =>
        {
            dragging = false;
            Commit(args.Canceled ? Percent : (int)slider.Value);
        }), true);
        slider.ValueChanged += (_, _) =>
        {
            if (updating) return;
            if (dragging) Preview((int)slider.Value);
            else Commit((int)slider.Value);
        };
        entry.TextChanged += (_, _) =>
        {
            if (!updating && Read() is int value) Preview(value, keepText: true);
        };
        entry.LostKeyboardFocus += (_, _) => Commit(Read() ?? Percent);
        entry.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Enter or Key.Escape)) return;
            args.Handled = true;
            Commit(args.Key == Key.Escape ? Percent : Read() ?? Percent);
            entry.SelectAll();
        };
    }

    private int? Read() => int.TryParse(entry.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
        ? Math.Clamp(value, 0, 100) : null;

    private void Preview(int value, bool keepText = false)
    {
        updating = true;
        slider.Value = value;
        if (!keepText) entry.Text = value.ToString(CultureInfo.InvariantCulture);
        hint.Text = description(value);
        updating = false;
    }

    internal void Restore(int value) => Preview(Percent = value);

    private void Commit(int value)
    {
        var previous = Percent;
        Restore(value);
        if (value != previous) changed();
    }
}
