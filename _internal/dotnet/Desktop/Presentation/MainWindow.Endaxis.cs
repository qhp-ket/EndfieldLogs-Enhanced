using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Endaxis;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class MainWindow
{
    private EndaxisWindow? axisWindow;

    private void OpenEndaxis()
    {
        if (axisWindow == null)
        {
            var client = new EndaxisClient(resources);
            axisWindow = new(client, settings, Track, ShowTheory, report => ShowAnalysis(report, null),
                () => { if (!closing && historyPage.AxisOverlay) ReturnLive(); }) { Owner = this, ShowInTaskbar = false };
            axisWindow.SetSelection(historyPage.EndaxisSelection);
            historyPage.EndaxisSelectionChanged += axisWindow.SetSelection;
            axisWindow.Closed += (_, _) =>
            {
                historyPage.EndaxisSelectionChanged -= axisWindow.SetSelection;
                axisWindow = null;
            };
            SyncAxisOverlay();
            axisWindow.Show();
        }
        else
        {
            if (axisWindow.WindowState == System.Windows.WindowState.Minimized)
                axisWindow.WindowState = System.Windows.WindowState.Normal;
            axisWindow.Activate();
        }
    }

    private void SyncAxisOverlay() => axisWindow?.SetOverlayState(overlays.Requirements.Contains("analysis_summary"),
        historyPage.AxisOverlay, history.DisplayedKey != null);

    private void ShowTheory(EvidenceObject report)
    {
        history.ReturnLive();
        historyPage.AxisOverlay = true;
        historyPage.UpdateState();
        summary.SetSnapshot(liveSnapshot);
        overlays.ShowHistory(report, "Endaxis 理论模拟");
        SyncAxisOverlay();
    }

    private void ShowAnalysis(EvidenceObject report, HistoryRecord? record)
    {
        // Use the main window only for initial placement. Native ownership would
        // keep the timeline above it and minimize both together.
        BattleAnalysisWindow window = new(report, settings, record, Notify, resources, placementAnchor: this);
        TrackAnalysis(window);
        window.Show();
    }

    internal void TrackAnalysis(BattleAnalysisWindow window)
    {
        analysisWindows.Add(window);
        window.Closed += (_, _) => analysisWindows.Remove(window);
    }
}
