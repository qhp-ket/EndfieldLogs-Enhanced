using System.Windows;
using EndfieldLogs.Core.Allocation;

namespace EndfieldLogs.Desktop.Overlays;

/// <summary>在已有 rDMG 条内按累计边界绘制，最后一段与总值对齐。</summary>
internal static class ContributionBar
{
    internal static string Tip(RDamageSources? sources) => sources is { } s
        ? $"\n伤害者区（淡红） {s.Attacker:N2}" + Items(s.Items.Direct)
            + $"\n拐区（淡橙） {s.Support:N2}" + Items(s.Items.Support)
            + (s.Resource is { } resource ? $"\n资源区（淡绿） {resource:N2}" : "")
        : "";

    private static string Items(ItemAmounts items) => items.Total <= 0 ? "" :
        $"\n  其中  武器 {items.Weapon:N2}  装备 {items.Equipment:N2}  套装 {items.Suit:N2}";

    internal static void Draw(OverlayDrawContext context, Rect area, RDamageSources s)
    {
        var resource = s.Resource ?? 0;
        var sum = s.Attacker + s.Support + resource;
        if (sum <= 0 || !double.IsFinite(sum) || area.Width <= 0) return;
        var first = area.Left + area.Width * (s.Attacker / sum);
        var second = area.Left + area.Width * ((s.Attacker + s.Support) / sum);
        void Fill(double left, double right, string color)
        {
            if (right > left) context.DrawRectangle(OverlayDrawing.Brush(color), null,
                new(left, area.Top, right - left, area.Height));
        }
        Fill(area.Left, first, "#55FA6468");
        Fill(first, second, "#62FFAB41");
        Fill(second, area.Right, "#5548CF86");
    }
}
