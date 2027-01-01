using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleAnalysisWindow
{
    internal static void InstallAnalysisStyles(FrameworkElement root) =>
        root.Resources.MergedDictionaries.Add(new() { Source = new Uri("/EndfieldLogs-Enhanced;component/Presentation/BattleControls.xaml", UriKind.Relative) });

    internal void ApplyAppearance()
    {
        var current = settings.Current; var dark = Ui.ApplyAppearance(this, current.ThemeMode, current.AnalysisFontPercent);
        ((FrameworkElement)Content).Resources["AnalysisFontSize"] = FontSize;
        timeline.ApplyPresentation(avatars, current.AnalysisFontPercent, current.ShowCharacterAvatars, current.CharacterAvatarPercent, dark);
        plot.ApplyAppearance(current.AnalysisFontPercent / 100d, dark);
        CompositionPage.ApplyAppearance(dark, current.AnalysisFontPercent);
        ApplyAllocationAppearance(dark, current.AnalysisFontPercent);
        SkillsPage.ApplyPresentation(avatars, current.ShowCharacterAvatars, current.CharacterAvatarPercent, current.AnalysisFontPercent, dark);
        SkillContributionsPage.ApplyPresentation(avatars, current.ShowCharacterAvatars, current.CharacterAvatarPercent, current.AnalysisFontPercent, dark);
    }
    private void DisplayOptions()
    {
        Window dialog = new() { Title = "显示设置", Owner = this, Width = 340, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        StackPanel body = new() { Margin = new(18) }; dialog.Content = body;
        var current = settings.Current;
        CheckBox follow = new() { Content = "跟随界面字号", IsChecked = current.UsesInterfaceFont, Margin = new(0, 0, 0, 6) };
        body.Children.Add(follow);
        var fontLabel = Ui.Text($"分析字号：{current.AnalysisFontPercent}%");
        body.Children.Add(fontLabel);
        Slider font = new() { Minimum = 80, Maximum = 180, TickFrequency = 5, IsSnapToTickEnabled = true, Value = current.AnalysisFontPercent, Margin = new(0, 4, 0, 12) };
        font.ValueChanged += (_, _) =>
        {
            if (font.Value != current.FontPercent) follow.IsChecked = false;
            fontLabel.Text = $"分析字号：{font.Value:0}%";
        };
        follow.Checked += (_, _) => font.Value = current.FontPercent;
        body.Children.Add(font);
        CheckBox portraits = new() { Content = "显示角色头像", IsChecked = settings.Current.ShowCharacterAvatars, Margin = new(0, 4, 0, 10) }; body.Children.Add(portraits);
        if (snapshot.Get("axis_sp") is not EvidenceArray)
            body.Children.Add(Ui.Button("角色统计与快照质量", () => Ui.ShowDialog(new BattleSummaryWindow(snapshot, settings) { Owner = dialog })));
        body.Children.Add(Ui.Text("头像比例")); Slider percent = new() { Minimum = 50, Maximum = 300, TickFrequency = 10, IsSnapToTickEnabled = true, Value = settings.Current.CharacterAvatarPercent, Margin = new(0, 4, 0, 12) }; body.Children.Add(percent);
        var save = Ui.Button("保存", () => dialog.DialogResult = true); save.IsDefault = true; body.Children.Add(save);
        CheckBox fallback = new() { Content = "固定起止配置回退", IsChecked = timeline.ShowFrameReference, Margin = new(0, 4, 0, 10),
            ToolTip = "缺少完整起止时，以首个实际命中点 + AKEData 配置时长显示虚线参考块；实线保留日志区间。" }; body.Children.Insert(body.Children.Count - 1, fallback);
        if (snapshot.Get("axis_sp") is EvidenceArray) fallback.Visibility = Visibility.Collapsed;
        if (Ui.ShowDialog(dialog) != true) return;
        settings.Update(current => current with { ShowCharacterAvatars = portraits.IsChecked == true, CharacterAvatarPercent = (int)percent.Value, BattleFontPercent = (int)font.Value, FollowInterfaceFont = follow.IsChecked == true }); ApplyAppearance();
        timeline.SetFrameReference(fallback.IsChecked == true); fallbackStatus.Visibility = timeline.ShowFrameReference ? Visibility.Visible : Visibility.Collapsed;
    }
}
