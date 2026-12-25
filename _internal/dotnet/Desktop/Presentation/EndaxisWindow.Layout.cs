using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EndfieldLogs.Runtime.Endaxis;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class EndaxisWindow
{
    private enum View { Damage, Events, Calculation, Export }
    private readonly Dictionary<View, Button> tabs = [];
    private static readonly SolidColorBrush Accent = new(Color.FromRgb(0, 148, 182));
    private readonly TextBlock fileName = Ui.Text("");
    private readonly TextBlock selection = Ui.Text("请在战斗日志中选择一场战斗");
    private readonly TextBlock scenarioLabel = Ui.Text("模拟方案");
    private readonly TextBlock status = Ui.Text("导出会将选中的战斗保存为 JSON 并自动打开。");
    private readonly TextBlock totals = Ui.Text("", 17);
    private readonly TextBlock source = Ui.Text("");
    private readonly ProgressBar progress = new() { Height = 3, Margin = new(0, 0, 0, 6) };
    private readonly ComboBox scenarios = new() { MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center,
        DisplayMemberPath = nameof(AxisScenario.Name), SelectedValuePath = nameof(AxisScenario.Id) };
    private readonly WrapPanel tabBar = new();
    private readonly WrapPanel footer = new() { Margin = new(0, 10, 0, 0) };
    private readonly Border body = new();
    private readonly StackPanel guidance = new() { VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, Margin = new(14) };
    private readonly TextBlock nextStep = Ui.Text("", 16);
    private readonly DataGrid players = Ui.Table();
    private readonly DockPanel damage = new();
    private readonly TextBox details = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(10), BorderThickness = new(0) };
    private DataGrid? events;
    private AxisResult? calculation, export;

    private Grid BuildLayout()
    {
        DockPanel root = new() { Margin = new(18, 16, 18, 12) };
        StackPanel header = new();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        header.Children.Add(Card(ProjectForm(), 10));
        DockPanel run = new() { Margin = new(2, 5, 0, 5) };
        foreach (var command in new[] { calculate, cancel })
        {
            DockPanel.SetDock(command, Dock.Right);
            command.Margin = new(10, 0, 0, 0);
            command.MinWidth = 110;
            run.Children.Add(command);
        }
        status.VerticalAlignment = VerticalAlignment.Center;
        run.Children.Add(status);
        header.Children.Add(run);
        header.Children.Add(progress);
        AddTab(View.Damage, "伤害统计");
        AddTab(View.Events, "模拟事件");
        AddTab(View.Calculation, "计算说明");
        AddTab(View.Export, "导出说明");
        header.Children.Add(tabBar);

        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        timeline.Margin = new(0, 0, 24, 6);
        footer.Children.Add(timeline);
        source.VerticalAlignment = VerticalAlignment.Center;
        source.Margin = new(0, 0, 12, 6);
        WrapPanel controls = new();
        controls.Children.Add(source);
        controls.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { overlay, live } });
        footer.Children.Add(controls);

        nextStep.FontWeight = FontWeights.SemiBold;
        guidance.Children.Add(nextStep);
        var description = Ui.Text("计算后可查看战斗时间轴，或将当前方案显示到已启用的伤害浮窗。");
        description.Opacity = .78;
        guidance.Children.Add(description);
        ConfigureTable();
        details.SetResourceReference(Control.BackgroundProperty, "PageCardBackground");
        details.SetResourceReference(Control.ForegroundProperty, "PageForeground");
        root.Children.Add(Card(body, 0));
        SelectView(View.Damage);
        return new Grid { Children = { root } };
    }

    private static Border Card(UIElement content, double padding)
    {
        Border card = new() { Child = content, BorderThickness = new(1), CornerRadius = new(6), Padding = new(padding) };
        card.SetResourceReference(Border.BackgroundProperty, "PageCardBackground");
        card.SetResourceReference(Border.BorderBrushProperty, "PageCardBorder");
        return card;
    }

    private Grid ProjectForm()
    {
        Grid grid = new();
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            grid.ColumnDefinitions.Add(new() { Width = width });
        for (int row = 0; row < 3; row++) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        void Place(FrameworkElement item, int row, int column)
        {
            item.Margin = new(column == 0 ? 0 : 14, row == 0 ? 0 : 8, 0, 0);
            item.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(item, row); Grid.SetColumn(item, column);
            grid.Children.Add(item);
        }
        foreach (var field in new[] { selection, fileName })
        {
            field.TextWrapping = TextWrapping.NoWrap;
            field.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        Place(Ui.Text("选中战斗"), 0, 0);
        Place(selection, 0, 1);
        save.HorizontalAlignment = HorizontalAlignment.Stretch;
        Place(save, 0, 2);
        Place(Ui.Text("工程文件"), 1, 0);
        fileName.FontWeight = FontWeights.SemiBold;
        Place(fileName, 1, 1);
        StackPanel files = new() { Orientation = Orientation.Horizontal };
        open.Margin = new(0, 0, 8, 0); reload.Margin = new(0);
        files.Children.Add(open); files.Children.Add(reload);
        Place(files, 1, 2);
        Place(scenarioLabel, 2, 0);
        Place(scenarios, 2, 1);
        Grid.SetColumnSpan(scenarios, 2);
        return grid;
    }

    private void ConfigureTable()
    {
        totals.FontWeight = FontWeights.SemiBold;
        totals.Margin = new(12, 8, 12, 4);
        DockPanel.SetDock(totals, Dock.Top);
        damage.Children.Add(totals);
        var note = Ui.Text("本地估算仅包含已支持的机制，按普通贡献算法分配。DPS 计至最后一次伤害。");
        note.Opacity = .78; note.Margin = new(12, 4, 12, 8);
        DockPanel.SetDock(note, Dock.Bottom);
        damage.Children.Add(note);
        Ui.Column(players, "干员", nameof(ParticipantRow.Name), width: 82);
        Ui.Column(players, "DMG", nameof(ParticipantRow.Damage), true, "N2", 125);
        Ui.Column(players, "伤害占比", "Share", true, "P2", 90);
        Ui.Column(players, "rDMG", nameof(ParticipantRow.RDamage), true, "N2", 125);
        Ui.Column(players, "DPS", nameof(ParticipantRow.Dps), true, "N2", 100);
        Ui.Column(players, "rDPS", nameof(ParticipantRow.RDps), true, "N2", 100);
        Ui.FitColumns(players);
        players.MinRowHeight = 32;
        damage.Children.Add(players);
    }

    private void AddTab(View view, string title)
    {
        var button = Ui.Button(title, () => SelectView(view));
        button.Margin = new(0);
        button.Padding = new(12, 5, 12, 5);
        Style tabStyle = new(typeof(Button), button.Style);
        tabStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        tabStyle.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        tabStyle.Triggers.Add(new Trigger { Property = IsMouseOverProperty, Value = true,
            Setters = { new Setter(Control.BackgroundProperty, new DynamicResourceExtension("PageButtonBackground")) } });
        button.Style = tabStyle;
        Border tab = new() { Child = button, Margin = new(0, 0, 6, 5), BorderThickness = new(0, 0, 0, 3) };
        tab.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = button });
        tabBar.Children.Add(tab);
        tabs.Add(view, button);
    }

    private static string TabLabel(string title, AxisResult? response) =>
        response?.Issues.Length > 0 ? $"{title} ({response.Issues.Length})" : title;

    private void SelectView(View view)
    {
        foreach (var (id, button) in tabs)
        {
            button.FontWeight = id == view ? FontWeights.SemiBold : FontWeights.Normal;
            ((Border)button.Parent).BorderBrush = id == view ? Accent : Brushes.Transparent;
        }
        if (view == View.Damage) body.Child = result == null ? guidance : damage;
        else if (view == View.Events && result != null) body.Child = events ??= EndaxisEvents.Build(result);
        else if ((view == View.Export ? export : calculation) is { } response)
            ShowMessage(response.Summary + Environment.NewLine + Environment.NewLine +
                (response.Issues.Length == 0 ? "未发现需要核对的项目。" : string.Join(Environment.NewLine, response.Issues)));
    }

    private void ShowMessage(string text)
    {
        details.Text = text;
        details.ScrollToHome();
        body.Child = details;
    }
}
