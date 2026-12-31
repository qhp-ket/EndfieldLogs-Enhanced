using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed class BattlePalette(bool dark)
{
    private static SolidColorBrush[] Colors(params string[] colors) => colors.Select(hex =>
    {
        SolidColorBrush brush = new((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }).ToArray();

    private static readonly SolidColorBrush[] OnDark = Colors("#52BDFF", "#49DE99", "#FFBA43", "#FF7FB9", "#B99AFF", "#FF8270");
    private static readonly SolidColorBrush[] OnLight = Colors("#006BC2", "#007849", "#A95100", "#BB196A", "#6641AD", "#B53B25");
    private readonly SolidColorBrush[] roles = dark ? OnDark : OnLight;
    internal SolidColorBrush Character(int index) => index < 0 ? Brushes.Gray : roles[index % roles.Length];

    internal SolidColorBrush Tint(int index)
    {
        var color = Character(index).Color;
        color.A = dark ? (byte)34 : (byte)24;
        SolidColorBrush tint = new(color);
        tint.Freeze();
        return tint;
    }

    internal Brush Background { get; } = dark ? new SolidColorBrush(Color.FromRgb(31, 34, 39)) : SystemColors.WindowBrush;
    internal Pen EnergyCurve { get; } = new Pen(new SolidColorBrush(dark ? Color.FromRgb(190, 196, 204) : Color.FromRgb(83, 88, 96)), 1.6) { DashStyle = DashStyles.Dash };
    internal Brush Ink { get; } = dark ? new SolidColorBrush(Color.FromRgb(233, 236, 240)) : SystemColors.ControlTextBrush;
    internal static bool Dark(string mode)
    {
        if (SystemParameters.HighContrast) return SystemColors.WindowColor.R < 128;
        if (mode != "system") return mode == "dark";
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int value && value == 0; }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return SystemColors.WindowColor.R < 128; }
    }
}
