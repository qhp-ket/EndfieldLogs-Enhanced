using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Endaxis;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Verification;

/// <summary>Render and inspect real history coordinates without a window or input injection.</summary>
internal static class BattlePresentationCheck
{
    internal static int Run(string source, string root, string output)
    {
        Dictionary<string, object?> result = [];
        void Check(string name, bool passed) { result[name] = passed; if (!passed) throw new InvalidOperationException(name); }
        var folder = Path.GetDirectoryName(Path.GetFullPath(output))!; Directory.CreateDirectory(folder);
        try
        {
            Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var files = new ResourceFiles(Path.Combine(root, "_internal"));
            var report = source.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
                ? new HistoryAnalyzer(files).Analyze(new HistoryCatalog().Read(source, trace: true)[0])
                : (EvidenceObject)EvidenceJson.Parse(File.ReadAllText(source));
            File.WriteAllText(Path.ChangeExtension(output, ".report.json"), PythonSortedJson.Serialize(report));
            Verify(report, files, root, output, Check);
            result["windows_shown"] = 0; result["passed"] = true;
            app.Shutdown();
            return 0;
        }
        catch (Exception error) { result["passed"] = false; result["error"] = error.ToString(); return 1; }
        finally { File.WriteAllText(output, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true })); }
    }
    internal static void Verify(EvidenceObject report, ResourceFiles files, string root, string output, Action<string, bool> Check)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(output))!;
        var canonical = PythonSortedJson.Serialize(report);
        var avatars = new AvatarCache(root);
        foreach (var dark in new[] { false, true })
        {
            BattleTimeline timeline = new(report, EnergyObservations.Rules(files), files);
            timeline.Configure("", false, 1, 1, false); timeline.SetViewport(0, 0, 1200, 1000);
            timeline.ApplyPresentation(avatars, 115, true, 100, dark);
            Layout(timeline); var originalHeight = timeline.DesiredSize.Height;
            Save(timeline, Path.ChangeExtension(output, dark ? ".dark.png" : ".light.png"));
            if (timeline.VisibleRows.Any(row => row.Owner == BattleTimeline.EnemyGroup))
            {
                Save(timeline, Path.ChangeExtension(output, dark ? ".dark-sections.png" : ".light-sections.png"), 690);
                Check($"enemy_section_not_operator_{dark}", timeline.SettingsAreas.All(area => area.Owner != BattleTimeline.EnemyGroup));
            }
            var areas = timeline.MarkAreas.Where(area => area.Bounds.X > timeline.LabelWidth + 4).ToArray();
            Check($"marks_drawn_{dark}", areas.Length > 0);
            Check($"all_marks_hover_and_select_{dark}", areas.All(area =>
            {
                var point = new Point(area.Bounds.X + area.Bounds.Width / 2, area.Bounds.Y + area.Bounds.Height / 2);
                return timeline.MarksAt(point).Contains(area.Mark) && timeline.HoverText(point).Contains(area.Mark.Name, StringComparison.Ordinal)
                    && timeline.HoverText(point).Contains("当前位置：", StringComparison.Ordinal)
                    && !timeline.HoverText(point).Contains("代码：") && !timeline.HoverText(point).Contains("chr_");
            }));
            var tiny = areas.Where(area => area.Mark.Skill is not null && area.Mark.Start == area.Mark.End).ToArray();
            Check($"point_evidence_clickable_{dark}", tiny.All(area => area.Bounds.Width >= 6));
            Check($"skill_types_have_distinct_colors_{dark}", BattleTimeline.SkillFill("战技") != BattleTimeline.SkillFill("连携")
                && BattleTimeline.SkillFill("连携") != BattleTimeline.SkillFill("大招"));
            timeline.Configure("", true, 1, 1, false);
            timeline.SetViewport(0, 0, 1200);
            Layout(timeline);
            Save(timeline, Path.ChangeExtension(output, dark ? ".dark-buffs.png" : ".light-buffs.png"), 860);
            Check($"combo_bands_match_casts_{dark}", timeline.ComboBandHits.All(band =>
                band.Mark.Skill != null && band.Mark.Skill.Category is "战技" or "大招" or "终结"));
            if (timeline.VisibleRows.Any(row => row.Owner == BattleTimeline.EnemyGroup))
            {
                timeline.Configure("", false, 1, 1.5, false);
                timeline.ToggleBuffs(BattleTimeline.EnemyGroup);
                Layout(timeline);
                Save(timeline, Path.ChangeExtension(output, dark ? ".dark-enemy.png" : ".light-enemy.png"), 900);
            }
            timeline.Configure("", false, 1, 1, false);
            timeline.SetViewport(0, 0, 1200, 1000);
            Layout(timeline);
            var renders = timeline.ContentRenderCount;
            timeline.SetReference(timeline.Duration / 2);
            Save(timeline, Path.ChangeExtension(output, dark ? ".dark-hover.png" : ".light-hover.png"));
            Check($"reference_does_not_redraw_report_{dark}", timeline.ContentRenderCount == renders);
            timeline.ApplyPresentation(avatars, 150, true, 100, dark); Layout(timeline);
            Save(timeline, Path.ChangeExtension(output, dark ? ".dark-large.png" : ".light-large.png"));
            Check($"large_font_sets_minimum_row_height_{dark}", timeline.FontScale == 1.5 && timeline.DesiredSize.Height > originalHeight);
            timeline.Configure("", false, 1, 1.8, false); Layout(timeline);
            Check($"graph_scale_increases_geometry_{dark}", timeline.DesiredSize.Height > originalHeight * 1.5);
            timeline.Configure("", false, 4, 1, true); timeline.SetViewport(420, 30, 1200, 700); Layout(timeline);
            Save(timeline, Path.ChangeExtension(output, dark ? ".dark-scrolled.png" : ".light-scrolled.png"));
            Check($"scrolled_frame_hover_uses_report_time_{dark}", timeline.HoverText(new(800, 8)).Contains("F", StringComparison.Ordinal));
        }
        Check("canonical_report_unchanged", canonical == PythonSortedJson.Serialize(report));
        var codec = new SettingsCodec(new(Path.Combine(folder, "profile"))); var defaults = codec.Decode(new(new Dictionary<string, EvidenceValue>()));
        BattleAnalysisWindow window = new(report, new SettingsStore(defaults, codec), resources: files);
        var sliders = Descendants<Slider>(window).ToArray(); var graph = sliders.Single(slider => slider.Maximum == 2.5);
        Check("default_graph_scale_150_percent", graph.Value == 1.5 && window.Plot.Height == 155 * graph.Value);
        graph.Value = 1.8;
        Check("graph_scale_also_resizes_curve", window.Plot.Height == 155 * 1.8);
        if (report.Get("axis_sp") is EvidenceArray)
        {
            Check("axis_control_hidden", window.Timeline.Control.Count == 0 && window.Timeline.Energy.Samples.Count > 0);
            Check("axis_readonly", window.InputPanel.Visibility == Visibility.Collapsed && window.Title.Contains("本地模拟"));
            Check("axis_standard_pages", !Descendants<TabItem>(window).Any(t => Equals(t.Header, "模拟事件")));
            var marks = window.Timeline.Marks.Where(m => m.Skill?.Events.Count > 0).ToArray();
            window.SetDetails(true);
            foreach (var mark in marks.Take(3)) window.Timeline.SelectMarks([mark]);
            Check("axis_hit_details", marks.Length > 0 && window.DetailsExpanded);
            window.Timeline.Configure("", true, 1, 1, false);
            Layout(window.Timeline);
            DamageOverlay overlay = new();
            Check("axis_overlay", BattleSummaryView.Rows(report).Length > 0 && overlay.Receive(
                new(new Dictionary<string, EvidenceValue> { ["type"] = new EvidenceText("analysis_summary"), ["snapshot"] = report }))
                && overlay.Measure(1).Hits.Any(h => h.Text.Contains("模拟数据")));
            EvidenceObject? preview = null, analysis = null;
            var simulation = new EndaxisWindow(new(files), new SettingsStore(defaults, codec),
                _ => throw new InvalidOperationException(), s => preview = s, s => analysis = s, () => preview = null);
            var panel = (Panel)simulation.Content;
            var choices = Descendants<ComboBox>(panel).Single();
            Check("axis_open_without_record", Command("打开工程…").IsEnabled && !Command("导出战斗为工程…").IsEnabled);
            simulation.SetSelection(new("trace.log", 0, 1798113600000, "测试", [], 0, 0, 1, 10, false, true, new(0, 0))
                { DungeonName = "模拟战斗", SquadNames = ["弭弗", "明河", "陈千语", "骏卫"] });
            Check("axis_export_enabled", Command("导出战斗为工程…").IsEnabled);
            simulation.BindProject("单场战斗.endaxis.json", new("", "one", [new AxisScenario("one", "实战还原")]),
                exported: new("已导出", ["采用默认配置"]));
            Check("axis_single_implicit", choices.Visibility == Visibility.Collapsed &&
                Equals(choices.SelectedValue, "one") && Command("计算").IsEnabled);
            simulation.Present(new("实战还原 · 本地估算 · 期望暴击", ["部分技能需核对"], report));
            simulation.SetOverlayState(true, false, false);
            Render("dark", 100, new Size(890, 600), "single");
            simulation.SetSelection(null);
            Check("axis_selection_independent", !Command("导出战斗为工程…").IsEnabled && Command("打开战斗时间轴").IsEnabled);
            simulation.BindProject("战斗复盘.endaxis.json", new("", "one",
                [new AxisScenario("two", "方案二"), new AxisScenario("one", "实战还原")]), previous: "removed",
                exported: new("已导出", ["采用默认配置"]));
            simulation.Present(new("实战还原 · 本地估算 · 期望暴击", ["部分技能需核对"], report));
            simulation.SetOverlayState(true, false, false);
            Check("axis_multiple_active", choices.Visibility == Visibility.Visible &&
                Equals(choices.SelectedValue, "one") && Command("计算方案").IsEnabled);
            Render("light", 100, new Size(890, 600), "light-100");
            Render("dark", 100, new Size(890, 600), "dark-100");
            Render("dark", 130, new Size(680, 550), "dark-130");
            void Render(string mode, int scale, Size size, string variant)
            {
                Ui.ApplyAppearance(simulation, mode, scale);
                panel.Background = simulation.Background;
                panel.Measure(size); panel.Arrange(new Rect(size)); panel.UpdateLayout();
                panel.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
                panel.UpdateLayout();
                Save(panel, Path.ChangeExtension(output, $".simulation-{variant}.png"));
            }
            Button Command(string label) => Descendants<Button>(panel).Single(b => Equals(b.Content, label));
            void Click(string label)
            {
                var command = Command(label);
                Check("axis_enabled_" + label, command.IsEnabled);
                command.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            Click("显示到浮窗");
            simulation.SetOverlayState(true, true, false);
            Check("axis_source_active", !Command("显示到浮窗").IsEnabled && Command("恢复实时").IsEnabled);
            Click("打开战斗时间轴");
            Click("模拟事件");
            Check("axis_events", Descendants<DataGrid>(panel).Single().Columns.Count >= 7);
            Click("计算说明 (1)");
            Check("axis_issues", Descendants<TextBox>(panel).Any(t => t.Text.Contains("部分技能")));
            Click("导出说明 (1)");
            Check("axis_export_notes", Descendants<TextBox>(panel).Any(t => t.Text.Contains("默认配置")));
            Click("伤害统计");
            Check("axis_same_report", ReferenceEquals(report, preview) && ReferenceEquals(report, analysis));
            Click("恢复实时");
            simulation.SetOverlayState(true, false, false);
            Check("axis_restored", preview == null && !Command("恢复实时").IsEnabled);
            Click("显示到浮窗");
            simulation.SetOverlayState(true, true, false);
            choices.SelectedIndex = 0;
            Check("axis_change_resets_preview", preview == null && !Command("打开战斗时间轴").IsEnabled);
            simulation.Present(new("方案二", [], report));
            simulation.SetOverlayState(false, false, false);
            Check("axis_no_overlay", !Command("显示到浮窗").IsEnabled);
            simulation.SetOverlayState(true, false, false);
            Click("显示到浮窗");
            simulation.SetOverlayState(true, true, false);
            simulation.Close();
            Check("axis_release", preview is null);
        }
        window.Close();
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        { if (child is T match) yield return match; foreach (var next in Descendants<T>(child)) yield return next; }
    }
    private static void Layout(FrameworkElement view)
    {
        view.Measure(new Size(1200, double.PositiveInfinity));
        view.Arrange(new Rect(0, 0, view.DesiredSize.Width, view.DesiredSize.Height)); view.UpdateLayout();
    }
    private static void Save(FrameworkElement view, string path, int maxHeight = int.MaxValue)
    {
        RenderTargetBitmap bitmap = new((int)Math.Ceiling(view.ActualWidth), Math.Min(maxHeight, (int)Math.Ceiling(view.ActualHeight)), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view); PngBitmapEncoder encoder = new(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
