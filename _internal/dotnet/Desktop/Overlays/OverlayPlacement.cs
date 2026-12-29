using System.Windows;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Desktop.Overlays;

/// <summary>Initial placement only. The two groups follow opposite edges of the work area.</summary>
internal readonly record struct OverlayPlacement(double Left, double Top, double Scale)
{
    // Fitting a short waiting panel must not replace the requested zoom with the temporary minimum.
    internal static Size Fit(Size natural, double zoom, Size min, Size available)
    {
        var scale = Math.Max(zoom, Math.Max(min.Width / natural.Width, min.Height / natural.Height));
        scale = Math.Min(scale, Math.Min(Math.Max(min.Width, available.Width) / natural.Width,
            Math.Max(min.Height, available.Height) / natural.Height));
        return new(Math.Ceiling(natural.Width * scale), Math.Ceiling(natural.Height * scale));
    }

    internal static OverlayPlacement? Default(OverlaySettings entry, Rect area)
    {
        if (entry.SourceType != "builtin") return null;
        // Coordinates are relative to the 1920 × 1052 example in the README, in work-area DIPs.
        const double width = 1920, height = 1052;
        var unit = Math.Min(area.Width / width, area.Height / height);
        OverlayPlacement At(double x, double y, double zoom) => new(
            x < width / 2 ? area.Left + x * unit : area.Right - (width - x) * unit,
            area.Top + y * unit, zoom * unit);

        return entry.SourceValue switch
        {
            "damage" when entry.ResourceAttribution => At(1214, 86, 1),
            "damage" => At(108, 9, 1),
            "combo_skill" => At(366, 446, 1.11),
            "buff_duration" => At(369, 625, 1.2),
            "ultimate" => At(1334, 530, 1.14),
            "special_resource" => At(1364, 806, 1),
            _ => null,
        };
    }
}
