using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleTimeline
{
    // These resources describe styles, never report data. Frozen instances can be retained
    // by successive drawing instructions without allocating one resource per mark/hit.
    private static T Frozen<T>(T value) where T : Freezable { value.Freeze(); return value; }
    private static readonly Brush trackTint = Frozen(new SolidColorBrush(Color.FromArgb(10, 128, 128, 128)));
    private static readonly Brush skillFill = Frozen(new SolidColorBrush(Color.FromRgb(132, 186, 230)));
    private static readonly Brush comboFill = Frozen(new SolidColorBrush(Color.FromRgb(239, 176, 106)));
    private static readonly Brush ultimateFill = Frozen(new SolidColorBrush(Color.FromRgb(225, 136, 142)));
    private static readonly Brush otherFill = Frozen(new SolidColorBrush(Color.FromRgb(164, 174, 185)));
    internal static Brush SkillFill(string? category) => category switch
        { "战技" => skillFill, "连携" => comboFill, "大招" or "终结" => ultimateFill, _ => otherFill };
    private static readonly Brush comboBand = Frozen(new SolidColorBrush(Color.FromArgb(112, 96, 157, 239)));
    private static readonly Pen comboSpentPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(55, 131, 215))), 1.6));
    private static readonly IReadOnlyDictionary<TimelineBuffKind, Brush> buffFills = new Dictionary<TimelineBuffKind, Brush>
    {
        [TimelineBuffKind.Combo] = Brushes.White,
        [TimelineBuffKind.Damage] = Tint(230, 147, 141),
        [TimelineBuffKind.Attack] = Tint(240, 174, 112),
        [TimelineBuffKind.Amplification] = Tint(186, 159, 231),
        [TimelineBuffKind.ArtsStrength] = Tint(110, 203, 213),
        [TimelineBuffKind.Fragile] = Tint(231, 135, 177),
        [TimelineBuffKind.Vulnerability] = Tint(244, 210, 99),
        [TimelineBuffKind.Resistance] = Tint(149, 139, 211),
        [TimelineBuffKind.Physical] = Tint(184, 190, 201),
        [TimelineBuffKind.Heat] = Tint(242, 125, 92),
        [TimelineBuffKind.Electric] = Tint(114, 168, 239),
        [TimelineBuffKind.Cryo] = Tint(153, 225, 247),
        [TimelineBuffKind.Nature] = Tint(148, 207, 136),
        [TimelineBuffKind.Other] = Tint(156, 176, 161)
    };
    private static Brush Tint(byte r, byte g, byte b) => Frozen(new SolidColorBrush(Color.FromRgb(r, g, b)));
    internal static Brush BuffFill(TimelineBuffKind kind) => buffFills[kind];
    private static readonly Brush markOutline = Frozen(new SolidColorBrush(Color.FromRgb(96, 106, 116)));
    private static readonly Pen gridPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(32, 128, 128, 128)), .7));
    private static readonly Pen groupPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(145, 123, 145, 161)), 1.5));
    private static readonly Pen sectionPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(190, 83, 143, 172)), 2));
    private static readonly Brush buffTint = Frozen(new SolidColorBrush(Color.FromArgb(16, 107, 163, 126)));
    private static readonly Brush enemyTint = Frozen(new SolidColorBrush(Color.FromArgb(36, 203, 102, 92)));
    private static readonly Brush enemyAccent = Frozen(new SolidColorBrush(Color.FromRgb(207, 103, 91)));
    private static readonly Pen subGroupPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(105, 128, 146, 154)), 1));
    private static readonly Brush sectionTint = Frozen(new SolidColorBrush(Color.FromArgb(32, 77, 156, 198)));
    private static readonly Pen axisGridPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(30, 128, 128, 128)), .7));
    private static readonly Pen labelPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(45, 128, 128, 128)), .8));
    private static readonly Pen labelDividerPen = Frozen(new Pen(labelPen.Brush, .7));
    private static readonly Pen labelHandlePen = Frozen(new Pen(Brushes.SteelBlue, 1.5));
    private static readonly Pen normalMarkPen = Frozen(new Pen(markOutline, 1));
    private static readonly Pen selectedMarkPen = Frozen(new Pen(Brushes.DodgerBlue, 2));
    private static readonly Pen fallbackMarkPen = Frozen(new Pen(markOutline, 1) { DashStyle = DashStyles.Dash });
    private static readonly Pen selectedFallbackPen = Frozen(new Pen(Brushes.DodgerBlue, 2) { DashStyle = DashStyles.Dash });
    private static readonly Pen originalRangePen = Frozen(new Pen(markOutline, 1.5));
    private static readonly Pen selectedRangePen = Frozen(new Pen(Brushes.DodgerBlue, 1.5));
    private static readonly Pen selectedInsetPen = Frozen(new Pen(Brushes.White, .8));
    private static readonly Pen buffPointPen = Frozen(new Pen(Brushes.AliceBlue, .8));
    private static readonly Pen damageHitPen = Frozen(new Pen(Brushes.IndianRed, 1.3));
    private static readonly Pen poisePen = Frozen(new Pen(Brushes.DarkGoldenrod, 1.9));
    private static readonly Pen poiseDividerPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(50, 128, 128, 128)), 1));
    private static readonly Brush[] controlColors = [
        Frozen(new SolidColorBrush(Color.FromRgb(128, 162, 184))), Frozen(new SolidColorBrush(Color.FromRgb(134, 172, 141))),
        Frozen(new SolidColorBrush(Color.FromRgb(183, 154, 118))), Frozen(new SolidColorBrush(Color.FromRgb(171, 141, 174)))];
}
