using System.Windows;
using System.Windows.Controls;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    private static void CheckCompositionPages(Action<FrameworkElement,string,double,double,int> layout,
        Action<FrameworkElement,string,double,double> save, Action<string,bool> check)
    {
        var sample = (EvidenceObject)EvidenceJson.Parse("""
            {"loadout":[
              {"character_key":"a","weapon_name":"孤舟","weapon_template":"wpn_funnel_0015",
               "weapon_catalog_skilllist":[{"skillName":"意志提升·大"},{"skillName":"攻击提升·大"},{"skillName":"压制·流霆"}],
               "suit_effects":[{"active":true,"suit_name":"壤流"}]},
              {"character_key":"c","weapon_template":"wpn_sword_0019","weapon_name":"O.B.J.轻芒",
               "weapon_catalog_skilllist":[{"skillName":"敏捷提升·中"},{"skillName":"攻击提升·中"},{"skillName":"流转·不羁锋芒"}],
               "suit_effects":[{"active":true,"suit_name":"拓荒"}]}
            ],"participants":[
              {"character_key":"a","character_name":"庄方宜","total_damage":920000,"total_rd":920000,"rdmg_sources":{"attacker":600000,"support":280000,"resource":40000,
                "items":{"direct":{"weapon":100000,"equipment":50000,"suit":30000,
                  "terms":{"1will":40000,"2atk":60000,"5will":30000,"5dmg_inc.pulse":20000,"6atk":30000}},
                  "support":{"weapon":165000,"suit":70000,"terms":{"3dmg_inc.pulse":55000,
                    "4dmg_inc.pulse|buff_wpn_funnel_0015_combo":80000,"4dmg_inc.pulse|buff_wpn_funnel_0015_ultimate":30000,
                    "7dmg_inc.pulse|buff_equipsuit_expend_spelldamage":70000}}}}},
              {"character_key":"b","character_name":"佩丽卡","total_damage":145000,"total_rd":145000,"rdmg_sources":{"attacker":25000,"support":120000,"resource":0,
                "items":{"support":{"weapon":45678,"suit":15000}}}},
              {"character_key":"c","character_name":"弧光","total_damage":190000,"total_rd":190000,"rdmg_sources":{"attacker":20000,"support":130000,"resource":40000,
                "items":{"support":{"weapon":43000,"suit":65000,
                  "terms":{"4dmg_inc.pulse|buff_wpn_sword_0019_up":43000,"7dmg_inc|buff_equipsuit_combosuit_01_adddamage":65000}}}}},
              {"character_key":"d","character_name":"阿列什","total_damage":84000,"total_rd":84000,"rdmg_sources":{"attacker":10000,"support":74000,"resource":0}}
            ],"timeline_events":[
              {"event_type":"damage","source_character_key":"a","event_key":"chr_0030_zhuangfy_normal_skill","event_name":"战技","rdps_contributions":[
                {"character_key":"a","character_name":"庄方宜","rdmg_sources":{"attacker":60000,"support":12000,"resource":0},
                 "support_terms":{"||arts_strength|5arts_strength":12000}},
                {"character_key":"b","character_name":"佩丽卡","rdmg_sources":{"attacker":0,"support":18000,"resource":10000},
                 "support_terms":{"buff_chr_0002_perlica_talent_1||atk|":16000,"buff_chr_0002_perlica_talent_2||dmg_inc|":2000},
                 "resource_terms":{"chr_0037_minghe_specialfracture_thunderskill":10000},
                 "resource_weights":{"chr_0037_minghe_specialfracture_thunderskill":2.25}}]}
            ],"role_skill_stats":[
              {"character_key":"a","character_name":"庄方宜","skill_name":"雷击","skill_key":"a_skill","total_damage":500000},
              {"character_key":"b","character_name":"佩丽卡","skill_name":"战技","skill_key":"b_skill","total_damage":145000},
              {"character_key":"c","character_name":"弧光","skill_name":"连携","skill_key":"c_combo_skill","total_damage":190000},
              {"character_key":"d","character_name":"阿列什","skill_name":"重击","skill_key":"d_normal_skill","total_damage":84000}
            ]}
            """);
        var labels = EvidenceView.Rows(sample.Get("participants")).ToDictionary(x => EvidenceView.Text(x.Get("character_key")), x => EvidenceView.Text(x.Get("character_name")));
        var points = Enumerable.Range(0, 13).Select(i => new DamageSeriesPoint(i * 1000,
            labels.Keys.Select((key, index) => (key, value: i * (4 - index) * 1000d)).ToDictionary(x => x.key, x => x.value))).ToArray();
        foreach (var theme in new[] { "dark", "light" })
        {
            var dark = theme == "dark";
            var page = new ContributionCompositionPage(sample);
            page.ApplyAppearance(dark, 100);
            TabControl tabs = new();
            BattleAnalysisWindow.InstallAnalysisStyles(tabs);
            tabs.Resources["AnalysisFontSize"] = 13d;
            foreach (var title in new[] { "战斗时间轴", "技能伤害构成", "技能贡献构成", "武器装备贡献明细", "敌方数据" })
                tabs.Items.Add(new TabItem { Header = title });
            ((TabItem)tabs.Items[3]).Content = page;
            tabs.SelectedIndex = 3;
            layout(tabs, theme, 940, 720, 100);
            check(theme + "_composition", page.Operators[1].Slot == 2 && page.ScrollableWidth == 0 &&
                Descendants<TextBlock>(page).Any(text => text.Text.Contains("装备")));
            save(tabs, theme + "-composition", 940, 720);
            var bars = Descendants<Grid>(tabs).Where(g => g.Tag is ContributionZone).ToArray();
            check(theme + "_shared_scale", bars.Length == 14 && bars.All(bar =>
                Math.Abs(bar.ColumnDefinitions.Take(3).Sum(c => c.ActualWidth) -
                    ((ContributionZone)bar.Tag).Amount / 920000 * bars[0].ActualWidth) < 2));
            check(theme + "_no_collapsed_item_controls", !Descendants<ItemContributionTable>(page).Any());
            var select = Descendants<Button>(page).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "庄方宜");
            select.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            layout(tabs, theme, 940, 720, 100);
            ItemContributionRow[] VisibleTerms() => Descendants<TextBlock>(page).Select(t => t.Tag).OfType<ItemContributionRow>().ToArray();
            check(theme + "_operator_items", page.SelectedSlot == 0 && VisibleTerms().Length == 9 &&
                VisibleTerms().Sum(r => r.Total) == 415000 && page.ScrollableWidth == 0 &&
                VisibleTerms().Any(r => r.Name == "孤舟 · 压制·流霆 · 消耗异常后战技电磁增伤" && r.Support == 80000));
            save(tabs, theme + "-equipment-terms", 940, 720);
            void Sort(ItemColumn column)
            {
                var button = Descendants<Button>(page).Single(b => Equals(b.Tag, column));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
                layout(tabs, theme, 940, 720, 100);
            }
            bool Ordered<T>(Func<ItemContributionRow, T> selector, bool ascending)
            {
                var rows = VisibleTerms();
                return rows.Length == 9 && rows.Select(r => r.Category).SequenceEqual(rows.Select(r => r.Category).Order()) &&
                    rows.GroupBy(r => r.Category).All(group => group.SequenceEqual(
                        ascending ? group.OrderBy(selector) : group.OrderByDescending(selector)));
            }
            check(theme + "_items_default_order", Ordered(r => r.Fraction, false));
            Sort(ItemColumn.Direct);
            check(theme + "_items_direct_order", Ordered(r => r.Direct, false) && VisibleTerms()[0].Direct == 60000);
            Sort(ItemColumn.Direct);
            check(theme + "_items_reverse_order", Ordered(r => r.Direct, true));
            Sort(ItemColumn.Name);
            check(theme + "_items_name_order", Ordered(r => r.Name, true));
            Sort(ItemColumn.Total);
            check(theme + "_items_total_order", Ordered(r => r.Total, false));
            Sort(ItemColumn.Support);
            check(theme + "_items_support_order", Ordered(r => r.Support, false));
            Sort(ItemColumn.Fraction);
            check(theme + "_items_share_order", Ordered(r => r.Fraction, false));
            Sort(ItemColumn.Fraction);
            check(theme + "_items_share_ascending", Ordered(r => r.Fraction, true));
            page.SelectOperator(2);
            layout(tabs, theme, 940, 720, 100);
            check(theme + "_operator_items_track_slot_after_sort", VisibleTerms().Length == 2 &&
                VisibleTerms().Any(r => r.Name == "套装效果 · 拓荒 · 全队伤害提升"));
            page.SelectOperator(3);
            layout(tabs, theme, 940, 720, 100);
            check(theme + "_operator_items_missing", VisibleTerms().Length == 0 &&
                Descendants<TextBlock>(page).Any(t => t.Text == "没有可核实的武器或装备贡献。"));
            page.SelectOperator(-1);
            var skills = new SkillCompositionPage(sample);
            skills.ApplyPresentation(new AvatarCache(""), false, 100, 100, dark);
            var plot = new DamagePlot { Height = 180 };
            plot.ApplyAppearance(1, dark);
            plot.SetSeries(new("rdmg", points, 0, points.Length, 12000), labels);
            DockPanel panel = new();
            DockPanel.SetDock(plot, Dock.Top);
            panel.Children.Add(plot);
            panel.Children.Add(skills);
            ((TabItem)tabs.Items[1]).Content = panel;
            tabs.SelectedIndex = 1;
            layout(tabs, theme, 1100, 440, 100);
            check(theme + "_skill_row_inks", skills.Table.Items.OfType<SkillCompositionPage.SkillRow>().Select(row => row.Accent).Distinct().Count() == 4);
            save(tabs, theme + "-role-colors", 1100, 440);
            check(theme + "_skill_filter_theme", skills.Character.Background == skills.Character.FindResource("PageButtonBackground"));
            check(theme + "_skill_filter_caption", Descendants<TextBlock>(skills.Character).Any(t => t.Text == "全部角色") &&
                Descendants<TextBlock>(skills.Table).Any(t => t.Text == "37.34%"));
            double? FirstShare() => skills.Table.Items.OfType<SkillCompositionPage.SkillRow>().First().Percent;
            check(theme + "_team_share", FirstShare() is > 37.34 and < 37.35);
            skills.Character.SelectedIndex = 1;
            check(theme + "_personal_share", FirstShare() is > 54.34 and < 54.35 && Equals(skills.Table.Columns[4].Header, "个人占比"));
            skills.Character.SelectedIndex = 0;
            check(theme + "_team_share_again", FirstShare() is > 37.34 and < 37.35 && Equals(skills.Table.Columns[4].Header, "全队占比"));
            var credits = new SkillCompositionPage(sample, true);
            credits.ApplyPresentation(new AvatarCache(""), false, 100, 100, dark);
            ((TabItem)tabs.Items[2]).Content = credits;
            tabs.SelectedIndex = 2;
            credits.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            layout(tabs, theme, 1150, 330, 100);
            var grid = credits.Table;
            check(theme + "_credit_columns", grid.Columns.Where(c => c.Visibility == Visibility.Visible).Select(c => c.Header).SequenceEqual(
                new[] { "角色", "分类", "技能", "贡献分区", "贡献", "全队占比", "次数", "平均单次", "最大单次" }));
            check(theme + "_credit_totals", grid.Items.Count == 5 && credits.Total.Text.Contains("100,000")
                && grid.Items[0] is SkillCompositionPage.SkillRow { Damage: 60000, Percent: 60 }
                && grid.Items[1] is SkillCompositionPage.SkillRow { Tint: System.Windows.Media.LinearGradientBrush bar }
                && Math.Abs(bar.GradientStops[1].Offset - 16d / 60) < .00001);
            save(tabs, theme + "-skill-contributions", 1150, 330);
            var menu = Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid)
                .First(header => Equals(header.Content, "贡献")).ContextMenu;
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            var countColumn = menu.Items.OfType<MenuItem>().Single(entry => Equals(entry.Header, "次数"));
            countColumn.IsChecked = false;
            countColumn.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            check(theme + "_column_menu", grid.Columns.Single(c => Equals(c.Header, "次数")).Visibility == Visibility.Collapsed && menu.Items.Count == 9);
            countColumn.IsChecked = true;
            countColumn.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            check(theme + "_column_restored", grid.Columns.Single(c => Equals(c.Header, "次数")).Visibility == Visibility.Visible);
            credits.Section.SelectedIndex = 2;
            credits.Character.SelectedValue = "b";
            credits.Merge.IsChecked = true;
            check(theme + "_credit_merge", grid.Items.Count == 1 && grid.Items[0] is SkillCompositionPage.SkillRow
                { Owner: "b", Section: "拐力区", Category: "天赋", Percent: 100, Damage: 18000, Count: 1, Maximum: 18000 }
                && credits.Total.Text.Contains("18.00%"));
            credits.Merge.IsChecked = false;
            credits.Section.SelectedIndex = 3;
            check(theme + "_credit_weight_column", grid.Columns[5].Visibility == Visibility.Visible &&
                Equals(grid.Columns[5].Header, "权重总和") && Equals(grid.Columns[6].Header, "区内占比"));
            check(theme + "_credit_terminal_resource", grid.Items[0] is SkillCompositionPage.SkillRow
                { Skill: "导电 → 殷雷", Section: "资源区", Percent: 100, Damage: 10000, Weight: 2.25 });
            layout(tabs, theme, 1220, 330, 100);
            save(tabs, theme + "-skill-resource-weights", 1220, 330);
            credits.Section.SelectedIndex = 1;
            check(theme + "_credit_weight_hidden", grid.Columns[5].Visibility == Visibility.Collapsed);
            check(theme + "_credit_empty_filter", grid.Items.Count == 0 && credits.Total.Text.Contains("0.00%"));
            tabs.SelectedIndex = 1;
            tabs.Resources["AnalysisFontSize"] = 19.5d;
            skills.ApplyPresentation(new AvatarCache(""), false, 100, 150, dark);
            layout(tabs, theme, 1260, 540, 150);
            save(tabs, theme + "-skills-large", 1260, 540);
            check(theme + "_analysis_font", skills.Character.FontSize == 19.5 &&
                tabs.Items.OfType<TabItem>().All(tab => tab.FontSize == 19.5) &&
                Descendants<TextBlock>(skills.Table).Any(t => t.Text == "角色" && t.FontSize == 19.5) &&
                Descendants<TextBlock>(skills.Table).Any(t => t.Text == "庄方宜" && t.FontSize == 19.5));
            tabs.SelectedIndex = 3;
            page.ApplyAppearance(dark, 150);
            layout(tabs, theme, 1260, 900, 150);
            check(theme + "_large_composition", page.ScrollableWidth == 0 && Descendants<TextBlock>(page).Any(t => t.Text == "武器" && t.FontSize == 19.5));
            save(tabs, theme + "-composition-large", 1260, 900);
            page.SelectOperator(0);
            page.ApplyAppearance(dark, 150);
            layout(tabs, theme, 1260, 900, 150);
            check(theme + "_large_item_labels", page.ScrollableWidth == 0 && VisibleTerms().Length == 9 &&
                Descendants<TextBlock>(page).Where(t => t.Tag is ItemContributionRow).All(t => t.FontSize == 19.5));
            save(tabs, theme + "-equipment-terms-large", 1260, 900);
        }
    }
}
