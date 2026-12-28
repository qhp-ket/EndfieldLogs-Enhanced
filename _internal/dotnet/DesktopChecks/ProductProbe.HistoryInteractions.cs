using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    private static void CheckHistoryWheel(HistoryRow sample, Action<string, bool> check, Action<HistoryList> layout)
    {
        var end = HistoryWheel.Destination(60, 60, 300, 40, -120);
        check("history_wheel_partial_and_reverse",
            end == 100 && HistoryWheel.Destination(60, 60, 300, 40, -30) == 70 &&
            HistoryWheel.Destination(68, end, 300, 40, -120) == 140 &&
            HistoryWheel.Destination(68, end, 300, 40, 120) == 28 &&
            HistoryWheel.Destination(298, 298, 300, 40, -120) == 300);
        check("history_wheel_bounded_burst", HistoryWheel.Destination(60, 100, 300, 40, -1200) == 140 &&
            HistoryWheel.Destination(160, 130, 300, 40, 1200) == 80);
        var offsets = Enumerable.Range(0, 10).Select(i => HistoryWheel.Offset(60, end, 16 * i)).ToArray();
        check("history_wheel_continuous_stop", offsets[0] == 60 && offsets[^1] == end &&
            offsets.Zip(offsets.Skip(1)).All(pair => pair.Second > pair.First && pair.Second - pair.First < 15));

        foreach (var cards in new[] { true, false })
        {
            var key = cards ? "brief" : "table";
            HistoryList list = new();
            HistoryColumn.Add(list, "战斗", nameof(HistoryRow.Name), item => item.Name);
            list.SetRecordLayout(cards);
            list.ItemsSource = Enumerable.Range(1, 400)
                .Select(i => new HistoryRow(sample.Record with { DungeonName = "记录 " + i })).ToArray();
            list.SelectedIndex = 1;
            layout(list);
            var panel = Descendants<VirtualizingStackPanel>(list).Single();
            check(key + "_history_recycling", VirtualizingPanel.GetScrollUnit(list) == ScrollUnit.Pixel &&
                panel.ScrollOwner.ScrollableHeight > 4000 && panel.Children.Count < 30);
            var first = (ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            var y = first.TranslatePoint(new(), list).Y;
            panel.SetVerticalOffset(9);
            layout(list);
            var move = y - first.TranslatePoint(new(), list).Y;
            check(key + "_partial_row_offset", Math.Abs(move - 9) < 1.1 && list.SelectedIndex == 1);
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -30) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
            first.RaiseEvent(wheel);
            check(key + "_wheel_reaches_inner_viewer", wheel.Handled == (SystemParameters.WheelScrollLines != 0));
            list.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        }
    }

    // This check needs no Window, dispatcher loop, capture or injected input.
    internal static void VerifyHistoryInteractions(Action<string, bool> check)
    {
        var temporary = Directory.CreateTempSubdirectory("endfield-history-interactions-");
        try
        {
            var codec = new SettingsCodec(new(temporary.FullName));
            using var history = new HistoryController(new(codec.Decode((EvidenceObject)EvidenceJson.Parse("{}")), codec),
                new HistoryIndex(Path.Combine(temporary.FullName, "cache")),
                (_, _) => throw new InvalidOperationException("事件路由检查不应分析报告"));
            var requests = 0;
            HistoryPage page = new(history, _ => requests++, message => throw new InvalidOperationException(message), () => { });
            var table = page.RecordsTable;
            table.SetRecordLayout(false);
            HistoryRecord record = new(Path.Combine(temporary.FullName, "trace_synthetic.log"), 0, 0, "测试记录", [],
                0, 0, 1, 1, false, true, new(0, 0));
            HistoryRow row = new(record); table.Items.Add(row); table.SelectedItem = row;
            page.Measure(new(1000, 900)); page.Arrange(new(0, 0, 1000, 900)); page.UpdateLayout();
            var container = (ListViewItem)table.ItemContainerGenerator.ContainerFromItem(row);
            var cell = Descendants<HistoryCell>(container).First();
            void DoubleClick(string name, object source, MouseButton button, int expected)
            {
                var before = requests;
                table.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button)
                    { RoutedEvent = Control.MouseDoubleClickEvent, Source = source });
                check(name, requests - before == expected);
            }
            DoubleClick("history_header_double_click_does_not_analyze", table.Columns[0].Header, MouseButton.Left, 0);
            DoubleClick("history_blank_double_click_does_not_analyze", table, MouseButton.Left, 0);
            DoubleClick("history_right_double_click_does_not_analyze", container, MouseButton.Right, 0);
            DoubleClick("history_row_double_click_requests_analysis", container, MouseButton.Left, 1);
            DoubleClick("history_cell_double_click_requests_analysis", cell, MouseButton.Left, 1);
            table.SetRecordLayout(true);
            page.Measure(new(1000, 900)); page.Arrange(new(0, 0, 1000, 900)); page.UpdateLayout();
            var recordText = Descendants<TextBlock>((ListViewItem)table.ItemContainerGenerator.ContainerFromItem(row)).First();
            DoubleClick("history_record_card_double_click_requests_analysis", recordText, MouseButton.Left, 1);
        }
        finally { temporary.Delete(true); }
    }
}
