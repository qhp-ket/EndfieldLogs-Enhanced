using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Desktop.Overlays;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleTimeline
{
    private AvatarCache? avatars;
    private bool showAvatars;
    private double avatarScale = 1, fontScale = 1;
    private BattlePalette palette = new(false);
    private Brush CanvasBackground => palette.Background;
    private Brush Ink => palette.Ink;
    private readonly Dictionary<(string Value, double Size, double Width, Brush Brush, double Dpi), FormattedText> textCache = [];
    private double RowHeight => Math.Max(Row * rowScale, 16 * fontScale + 12);
    internal int AvatarCount { get; private set; }
    internal double FontScale => fontScale;
    internal void ApplyPresentation(AvatarCache cache, int fontPercent, bool portraits, int portraitPercent, bool dark)
    {
        avatars = cache; fontScale = Math.Clamp(fontPercent / 100d, .8, 1.8); showAvatars = portraits; avatarScale = Math.Clamp(portraitPercent / 100d, .5, 3); palette = new(dark);
        hoverTip.FontSize = 14 * fontScale;
        hoverTip.FontFamily = typeface.FontFamily; hoverTip.Background = CanvasBackground; hoverTip.Foreground = Ink;
        textCache.Clear(); InvalidateMeasure(); InvalidateVisual();
    }
    private double PortraitSize(double height) => showAvatars ? Math.Min(Math.Min(24 * avatarScale * rowScale, height - 8), CharacterWidth * .4) : 0;
    // Enemy effects form their own section. Keep its title and filter in one
    // control, with the same right edge and menu split as operator controls.
    private double DrawBuffButton(DrawingContext dc, string owner, double middle)
    {
        var enemy = owner == EnemyGroup;
        var open = openedBuffs.Contains(owner);
        var scale = Math.Min(fontScale, CharacterWidth / 136);
        var compact = !enemy && CharacterWidth < 158 * fontScale;
        var right = viewportX + CharacterWidth - 5;
        var width = (enemy ? 98 : compact ? 36 : 60) * scale;
        var rect = new Rect(right - width, middle - 11 * scale, width, 22 * scale);
        var split = right - 17 * scale;
        dc.DrawRoundedRectangle(open ? sectionTint : trackTint, open ? sectionPen : labelDividerPen, rect, 4, 4);
        dc.DrawLine(labelPen, new(split, rect.Top), new(split, rect.Bottom));
        var title = enemy ? (open ? "▾  敌方 BUFF" : "▸  敌方 BUFF") : compact ? "B" : "BUFF";
        Text(dc, title, new(rect.Left + 5 * scale, middle - 8 * scale), Ink, 11 * scale / fontScale);
        Text(dc, "▾", new(split + 4 * scale, middle - 9 * scale), Ink, 12 * scale / fontScale);
        buffButtons.Add((new(rect.Left, rect.Top, split - rect.Left, rect.Height), owner, false));
        buffButtons.Add((new(split, rect.Top, right - split, rect.Height), owner, true));
        return rect.Left;
    }

    private void DrawGroupLabels(DrawingContext dc, IReadOnlyList<Track> tracks, double rowHeight)
    {
        AvatarCount = 0; var row = 0;
        foreach (var group in tracks.GroupBy(track => track.Owner))
        {
            var count = group.Sum(track => track.Rows);
            var height = group.Where(track => !track.Buff).Sum(track => track.Rows) * rowHeight;
            var top = Header + row * rowHeight;
            var middle = top + height / 2;
            var enemy = group.Key == EnemyGroup;
            var size = enemy ? 0 : PortraitSize(height);
            var slot = ownerOrder.GetValueOrDefault(group.Key, -1);
            var accent = enemy ? enemyAccent : palette.Character(slot);
            if (enemy) dc.DrawRectangle(enemyTint, null, new(viewportX, top, Math.Max(0, ActualWidth - viewportX), height));
            else dc.DrawRectangle(palette.Tint(slot), null, new(viewportX, top, Labels, height));
            dc.DrawRectangle(accent, null, new(viewportX, top, 4, height));
            dc.DrawLine(enemy ? sectionPen : groupPen, new(viewportX, top), new(ActualWidth, top));
            if (height < count * rowHeight)
            {
                var buffTop = top + height;
                var buffHeight = count * rowHeight - height;
                dc.DrawRectangle(buffTint, null, new(viewportX, buffTop, Labels, buffHeight));
                dc.DrawLine(subGroupPen, new(viewportX, buffTop), new(ActualWidth, buffTop));
                dc.DrawRectangle(accent, null, new(viewportX + 8, buffTop + 4, 2, buffHeight - 8));
            }
            var right = viewportX + CharacterWidth - 5;
            if (buffTracks.ContainsKey(group.Key)) right = DrawBuffButton(dc, group.Key, middle) - 3;
            if (enemy)
            {
                row += count;
                continue;
            }
            var gear = Math.Min(22 * fontScale, CharacterWidth * .16);
            right -= gear;
            settingsAreas.Add((new(right, middle - gear / 2, gear, gear), group.Key));
            Text(dc, "⚙", new(right, middle - gear / 2), Ink, gear * .77 / fontScale);
            var name = names[group.Key];
            if (size > 0)
                size = Math.Clamp(right - viewportX - 14 * fontScale * Math.Min(name.Length, 3) - 16, Math.Min(16, size), size);
            var left = viewportX + 10 + (size > 0 ? size + 4 : 0);
            Text(dc, name, new(left, middle - 10 * fontScale), Ink, width: Math.Max(1, right - left));
            labelHitAreas.Add((new(viewportX, top, Math.Max(0, right - viewportX), height), name));
            if (size > 0 && avatars?.Get(group.Key) is { } image)
            {
                var area = new Rect(viewportX + 8, Header + row * rowHeight + (height - size) / 2, size, size);
                dc.PushClip(new EllipseGeometry(area));
                var ratio = Math.Max(size / image.PixelWidth, size / image.PixelHeight); var width = image.PixelWidth * ratio; var imageHeight = image.PixelHeight * ratio;
                dc.DrawImage(image, new(area.X + (size - width) / 2, area.Y + (size - imageHeight) / 2, width, imageHeight)); dc.Pop(); AvatarCount++;
            }
            row += count;
        }
    }
}
