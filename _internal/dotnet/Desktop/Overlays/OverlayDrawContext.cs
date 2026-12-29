using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EndfieldLogs.Desktop.Overlays;

/// <summary>Immediate module commands. Product windows draw directly.</summary>
internal abstract class OverlayDrawContext
{
    internal abstract void DrawRectangle(Brush? brush, Pen? pen, Rect rect);
    internal abstract void DrawRoundedRectangle(Brush? brush, Pen? pen, Rect rect, double radiusX, double radiusY);
    internal abstract void DrawEllipse(Brush? brush, Pen? pen, Point center, double radiusX, double radiusY);
    internal abstract void DrawLine(Pen pen, Point from, Point to);
    internal abstract void DrawGeometry(Brush? brush, Pen? pen, Geometry geometry);
    internal abstract void DrawImage(BitmapSource image, Rect rect);
    internal abstract void DrawDrawing(Drawing drawing);
    internal abstract void DrawText(FormattedText text, Drawing drawing, Point origin, Pen? edge);
    internal abstract void PushTransform(Transform transform);
    internal abstract void PushOpacity(double opacity);
    internal abstract void PushClip(Geometry clip);
    internal virtual void PushScale(double scale) => PushTransform(new ScaleTransform(scale, scale));
    internal virtual void PushTranslation(double x, double y) => PushTransform(new TranslateTransform(x, y));
    internal virtual void PushClip(Rect clip) => PushClip(new RectangleGeometry(clip));
    internal abstract void Pop();
}
