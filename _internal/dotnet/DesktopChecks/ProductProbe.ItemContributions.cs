using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    private static void CheckHitItemPages(SettingsCodec codec, Action<FrameworkElement,string,double,double,int> layout,
        Action<FrameworkElement,string,double,double> save, Action<string,bool> check)
    {
        var sample = (EvidenceObject)EvidenceJson.Parse("""
            {"battle":{"duration_ms":3000,"total_damage":300,"dungeon_name":"分配明细"},
             "loadout":[{"character_key":"chr_0029_pograni","weapon_template":"wpn_sword_0012","weapon_name":"热熔切割器",
                "weapon_catalog_skilllist":[{"skillName":"意志提升·大"},{"skillName":"攻击提升·大"},{"skillName":"流转·高热解放"}],
                "suit_effects":[{"active":true,"suit_name":"拓荒"}]}],
             "participants":[{"character_key":"chr_0031_mifu","character_name":"弭弗","total_damage":300,"total_rd":280},
                {"character_key":"chr_0029_pograni","character_name":"骏卫","total_damage":0,"total_rd":20}],
             "casts":[{"character_key":"chr_0031_mifu","axis_cast_id":"1","skill_key":"chr_0031_mifu_normalskill_3",
                "category":"战技","ts_ms_from_start":300,"end_ms_from_start":800}],
             "timeline_events":[
              {"event_type":"damage","axis_cast_id":"1","event_key":"buff_physical_do_crushed","lane_type":"skill","source_character_key":"chr_0031_mifu","ts_ms_from_start":320,"value":200,"rdps_basis_value":200,
               "rdps_contributions":[{"character_key":"chr_0031_mifu","value":200,"rdmg_sources":{"attacker":200,"support":0}}]},
              {"event_type":"damage","axis_cast_id":"1","event_key":"buff_physical_do_crushed","lane_type":"skill","source_character_key":"chr_0031_mifu","ts_ms_from_start":730,"value":100,"rdps_basis_value":80,
               "rdps_contributions":[{"character_key":"chr_0031_mifu","value":80,"rdmg_sources":{"attacker":80,"support":0,"items":{"direct":{"equipment":10,"terms":{"5str":3,"5will":7}}}}},
                 {"character_key":"chr_0029_pograni","value":20,"rdmg_sources":{"attacker":0,"support":20,
                  "items":{"support":{"weapon":14,"suit":6,"terms":{"4atk|buff_wpn_sword_0012_atk_up":12,"2atk":2,"7dmg_inc|buff_equipsuit_combosuit_01_adddamage":6}}}}}]}
             ]}
            """);
        var events = ((EvidenceArray)sample.Get("timeline_events")).Items.Cast<EvidenceObject>().ToArray();
        foreach (var theme in new[] { "dark", "light" })
        {
            var settings = new SettingsStore(codec.Decode((EvidenceObject)EvidenceJson.Parse("{}")) with { ThemeMode = theme }, codec);
            BattleAnalysisWindow window = new(sample, settings);
            try
            {
                var content = (FrameworkElement)window.Content;
                window.Content = null;
                void Show() => layout(content, theme, 1160, 760, 100);
                void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));
                Show();
                var toolbar = (WrapPanel)window.InputPanel.Parent;
                var fit = Descendants<Button>(toolbar).Single(b => Equals(b.Content, "适合窗口"));
                var centers = toolbar.Children.OfType<FrameworkElement>()
                    .Append(fit)
                    .Where(child => child.Visibility == Visibility.Visible)
                    .Concat(window.InputPanel.Children.OfType<FrameworkElement>())
                    .Select(Center).ToArray();
                double Center(FrameworkElement child) => child.TranslatePoint(new(0, child.ActualHeight / 2), toolbar).Y;
                check(theme + "_timeline_toolbar_center", centers.Length >= 9 && centers.Max() - centers.Min() < 1);
                check(theme + "_curve_selector_in_plot", !Descendants<ComboBox>(toolbar).Any(b => b.Items.Contains("累计 rDMG"))
                    && Descendants<ComboBox>(content).Single(b => b.Items.Contains("累计 rDMG")).Parent == window.Plot.Parent);
                save(content, theme + "-toolbar", 1160, 360);
                content.Resources["AnalysisFontSize"] = 19.5;
                layout(content, theme, 800, 760, 150);
                var sliders = Descendants<Slider>(toolbar);
                check(theme + "_timeline_scale_pairs", sliders.Length == 2 && toolbar.ActualHeight > 60 &&
                    sliders.All(s => s.Parent is StackPanel group && group.Children[0] is TextBlock label &&
                        Math.Abs(Center(label) - Center(s)) < 1 && group.ActualWidth <= toolbar.ActualWidth));
                var zoom = sliders.Single(s => s.Maximum == 10);
                check(theme + "_fit_follows_time_zoom", zoom.Parent is StackPanel timeControls &&
                    timeControls.Children.IndexOf(fit) == timeControls.Children.IndexOf(zoom) + 1 &&
                    Math.Abs(Center(fit) - Center(zoom)) < 1);
                save(content, theme + "-toolbar-wrapped", 800, 240);
                content.Resources["AnalysisFontSize"] = window.FontSize;
                Show();
                var timeline = window.Timeline;
                var area = timeline.MarkAreas.First(a => a.Mark.Skill != null);
                var point = new Point(area.Bounds.X + area.Bounds.Width / 2, area.Bounds.Y + area.Bounds.Height / 2);
                timeline.SelectAt(point, 1);
                timeline.SelectAt(new Point(-1, -1), 2);
                check(theme + "_single_or_empty_click_keeps_details_closed", !window.DetailsExpanded);
                timeline.SelectAt(point, 2);
                Show();
                check(theme + "_skill_double_click_opens_details", window.DetailsExpanded &&
                    window.OverviewEvidence.Contains(area.Mark.Name, StringComparison.Ordinal));
                var tabs = window.DetailsPages;
                Button ActionButton(string title) => Descendants<Button>(tabs).Single(b => Equals(b.Content, title));
                var collapse = ActionButton("收起详情");
                var maximize = ActionButton("最大化详情");
                Point Position(FrameworkElement child) => child.TranslatePoint(new(0, 0), tabs);
                check(theme + "_detail_actions_top_right", Position(collapse).Y < 5 &&
                    Math.Abs(Position(collapse).X + collapse.ActualWidth - tabs.ActualWidth) < 1 &&
                    Position(maximize).X > Position((TabItem)tabs.Items[3]).X + ((TabItem)tabs.Items[3]).ActualWidth - 1);
                content.Resources["AnalysisFontSize"] = 23.4;
                layout(content, theme, 800, 760, 180);
                check(theme + "_detail_actions_allow_tab_wrap", tabs.Items.Cast<TabItem>().All(t =>
                    Position(t).X + t.ActualWidth <= Position(maximize).X + 1) && Position(collapse).Y < 5 &&
                    Position(collapse).X + collapse.ActualWidth <= tabs.ActualWidth + 1);
                save(content, theme + "-detail-large", 800, 760);
                content.Resources["AnalysisFontSize"] = window.FontSize;
                Show();
                var height = window.DetailsHeight;
                Click(maximize);
                Show();
                check(theme + "_detail_maximize", window.DetailsHeight > height && Equals(maximize.Content, "还原详情"));
                Click(maximize);
                Show();
                check(theme + "_detail_restore", Math.Abs(window.DetailsHeight - height) < 1);
                Click(collapse);
                Show();
                check(theme + "_detail_collapse", !window.DetailsExpanded);
                timeline.SelectAt(point, 2);
                Show();
                window.DetailsPages.SelectedIndex = 2;
                timeline.SelectAt(point, 2);
                check(theme + "_detail_double_click_keeps_tab", window.DetailsExpanded && tabs.SelectedIndex == 2);
                var hits = window.HitTable;
                var order = CollectionViewSource.GetDefaultView(hits.ItemsSource);
                order.SortDescriptions.Add(new(nameof(BattleAnalysisWindow.HitRow.Damage), ListSortDirection.Ascending));
                Show();
                check(theme + "_hit_terms_lazy", !Descendants<ItemContributionTable>(content).Any() &&
                    hits.Items[0] is BattleAnalysisWindow.HitRow { Damage: 100, Skill: "猛击" });
                save(content, theme + "-hit-list", 1160, 760);
                var button = Descendants<Button>(hits).Single(b => b.CommandParameter is BattleAnalysisWindow.HitRow { Damage: 100 });
                Click(button);
                Show();
                var terms = Descendants<TextBlock>(window.DetailsPages).Select(t => t.Tag).OfType<ItemContributionRow>().ToArray();
                check(theme + "_clicked_hit_only", window.DetailsPages.SelectedIndex == 1 &&
                    window.ContributionTable.Items.Cast<ContributionShare>().Sum(x => x.Value) == 100 &&
                    terms.Length == 5 && terms.Sum(x => x.Support) == 20 &&
                    terms.Any(x => x.Name == "热熔切割器 · 流转·高热解放 · 全队攻击力提升" && x.Fraction == .6) &&
                    window.RawEvidence == PythonSortedJson.Serialize(events[1]));
                save(content, theme + "-hit-terms", 1160, 760);
                window.MaximizeDetails(true);
                Show();
                save(content, theme + "-hit-terms-full", 1160, 760);
                var tables = Descendants<ItemContributionTable>(window.DetailsPages);
                var sort = Descendants<Button>(tables[1]).Single(b => Equals(b.Tag, ItemColumn.Fraction));
                Click(sort);
                Show();
                check(theme + "_hit_terms_synced_sort", tables.Length == 2 &&
                    tables.SelectMany(t => Descendants<TextBlock>(t)).Select(t => t.Tag)
                        .OfType<ItemContributionRow>().Select(r => r.Total).SequenceEqual(new double[] { 3, 7, 2, 12, 6 }));

                Click(Descendants<Button>(window.DetailsPages).Single(b => Equals(b.Content, "返回逐击")));
                Show();
                check(theme + "_back_to_sorted_hits", window.DetailsPages.SelectedIndex == 2 &&
                    hits.SelectedIndex == 0 && ReferenceEquals(order, CollectionViewSource.GetDefaultView(hits.ItemsSource)));
                window.DetailsPages.SelectedIndex = 1;
                Show();
                check(theme + "_skill_scope_restored", window.ContributionTable.Visibility == Visibility.Visible &&
                    window.ContributionTable.Items.Cast<ContributionShare>().Sum(x => x.Value) == 300 &&
                    !Descendants<ItemContributionTable>(content).Any());
            }
            finally { window.Close(); }
        }
    }
}
