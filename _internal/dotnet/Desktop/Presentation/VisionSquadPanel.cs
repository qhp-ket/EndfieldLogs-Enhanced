using System.Windows;
using System.Windows.Controls;
using EndfieldLogs.Runtime.Vision;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class VisionSquadPanel : StackPanel
{
    private sealed record Choice(string Key, string Name)
    {
        public override string ToString() => Name;
    }
    private readonly List<(ComboBox Member, ComboBox Rank, TextBlock Cost)> rows = [];
    private readonly TextBlock diagnostic = Ui.Text("");
    internal event Action? Changed;

    internal VisionSquadPanel(IReadOnlyList<VisionMember> initial)
    {
        Margin = new(12, 8, 12, 12);
        Children.Add(Ui.Text("优先使用抓包识别的队伍。未抓包时按下列顺序识别，留空的槽位只显示位置号。"));
        var options = new[] { new Choice("", "仅位置号") }.Concat(UltimateRules.Operators
            .OrderBy(c => c.Name, StringComparer.CurrentCulture).Select(c => new Choice(c.Key, c.Key switch
            {
                "chr_0002_endminm" => "管理员（男）", "chr_0003_endminf" => "管理员（女）",
                "chr_9000_endmin" => "管理员（通用）", _ => c.Name,
            }))).ToArray();
        var ranks = new[] { "潜能未知", "0 潜", "1 潜", "2 潜", "3 潜", "4 潜", "5 潜" };
        for (int i = 0; i < 4; i++)
        {
            var selected = initial.FirstOrDefault(m => m.Slot == i);
            WrapPanel line = new() { Margin = new(0, 9, 0, 0) };
            var label = Ui.Text($"位置 {i + 1}");
            label.VerticalAlignment = VerticalAlignment.Center; label.Margin = new(0, 0, 14, 0);
            ComboBox member = new() { ItemsSource = options, SelectedValuePath = "Key", MinWidth = 150, Margin = new(0, 0, 12, 0) };
            ComboBox rank = new() { ItemsSource = ranks, MinWidth = 125, Margin = new(0, 0, 12, 0) };
            var cost = Ui.Text(""); cost.VerticalAlignment = VerticalAlignment.Center;
            rows.Add((member, rank, cost));
            line.Children.Add(label); line.Children.Add(member); line.Children.Add(rank); line.Children.Add(cost);
            member.SelectedValue = selected?.CharacterKey ?? "";
            rank.SelectedIndex = (selected?.Potential ?? -1) + 1;
            void Update()
            {
                var rule = UltimateRules.Find(member.SelectedValue as string ?? "");
                rank.IsEnabled = rule?.Potential is not null;
                var maximum = rule?.Cost(Rank(rank));
                cost.Text = maximum.HasValue ? $"满充能 {maximum:0.##}" : rule is null ? "充能百分比" : "选择潜能后显示充能值";
                Changed?.Invoke();
            }
            member.SelectionChanged += (_, _) =>
            {
                if (rank.SelectedIndex != 0) rank.SelectedIndex = 0;
                else Update();
            };
            rank.SelectionChanged += (_, _) => Update();
            Update(); Children.Add(line);
        }
        var hint = Ui.Text("仅充能上限随潜能变化的干员需要设置潜能。抓包未提供潜能时，使用同一位置、同一干员的手动设置。");
        hint.Margin = new(0, 10, 0, 0); hint.Opacity = .8; Children.Add(hint);
        var head = Ui.Text("终结技充能诊断"); head.FontWeight = FontWeights.SemiBold; head.Margin = new(0, 20, 0, 6);
        Children.Add(head); Children.Add(diagnostic);
        var note = Ui.Text("打开此窗口或启用终结技浮窗期间统计实体事件。缺失值和默认零值不作实测。≈ 表示画面估算，识别到就绪图标才会高亮。");
        note.Margin = new(0, 8, 0, 0); note.Opacity = .78; Children.Add(note);
        SetDiagnostic("");
    }
    private static int? Rank(ComboBox rank) => rank.SelectedIndex > 0 ? rank.SelectedIndex - 1 : null;
    public IReadOnlyList<VisionMember> Members()
    {
        List<VisionMember> members = [];
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].Member.SelectedItem is Choice { Key.Length: > 0 } item)
                members.Add(new(i, item.Key, item.Name, Potential: Rank(rows[i].Rank)));
        return members;
    }
    public void SetDiagnostic(string value) => diagnostic.Text = value.Length == 0 ? "启动抓包后显示同步统计。" : value;
}
