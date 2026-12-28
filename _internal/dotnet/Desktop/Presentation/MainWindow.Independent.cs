using System.Windows;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class MainWindow
{
    private VisionSettingsWindow? visionSettings;
    internal void ShowVisionSettings()
    {
        if (closing) return;
        if (visionSettings is { } existing)
        {
            if (!existing.IsVisible) existing.Show();
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        try
        {
            // A modal WPF dialog also disables the native overlay HWNDs on this thread.
            var window = new VisionSettingsWindow(independent, settings) { ShowInTaskbar = false };
            visionSettings = window;
            window.Closed += (_, _) =>
            {
                visionSettings = null;
                if (!closing) UpdateRequirements();
            };
            window.Owner = this;
            UpdateRequirements();
            window.Show();
        }
        catch (Exception error)
        {
            visionSettings?.Close();
            Notify("图像识别设置不可用：" + error.Message);
        }
    }
    private void ShowInputSettings()
    {
        if (closing) return;
        try
        {
            InputSettingsWindow dialog = new(settings.Current.InputSettings) { Owner = this };
            if (Ui.ShowDialog(dialog) == true) settings.Update(current => current with { InputSettings = dialog.Value });
        }
        catch (Exception error) { Notify("输入设置不可用：" + error.Message); }
    }
}
