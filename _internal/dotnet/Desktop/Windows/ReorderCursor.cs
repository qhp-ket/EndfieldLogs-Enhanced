using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace EndfieldLogs.Desktop.Windows;

/// <summary>A smaller system arrow with a dashed outline for moving a list item.</summary>
internal sealed class ReorderCursor
{
    private readonly Dictionary<int, Cursor> cursors = [];

    internal Cursor Get(DpiScale dpi)
    {
        var size = (int)Math.Clamp(Math.Round(SystemParameters.CursorWidth * dpi.DpiScaleX), 24, 192);
        if (!cursors.TryGetValue(size, out var cursor))
            cursors[size] = cursor = Create(size);
        return cursor;
    }

    private static Cursor Create(int size)
    {
        const int IdcArrow = 32512;
        var arrow = LoadCursorW(0, IdcArrow);
        if (arrow == 0 || !GetIconInfo(arrow, out var info)) return Cursors.Arrow;
        // LoadCursor returns a shared cursor. Only GetIconInfo's bitmap copies belong to us.
        if (info.Mask != 0) DeleteObject(info.Mask);
        if (info.Color != 0) DeleteObject(info.Color);
        var image = Imaging.CreateBitmapSourceFromHIcon(arrow, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var side = Math.Round(size * .85);
        DrawingVisual visual = new();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var drawing = visual.RenderOpen())
        {
            // Alternating black and white dashes stay visible on both light and dark lists.
            var stroke = Math.Max(1, Math.Round(size / 34d));
            var dash = Math.Round(size / 13d);
            var start = Math.Round(size * .38) + stroke / 2;
            var frame = new Rect(start, start, 6 * dash, 4 * dash);
            drawing.DrawRectangle(null, new Pen(Brushes.White, stroke), frame);
            drawing.DrawRectangle(null, new Pen(Brushes.Black, stroke)
            {
                DashCap = PenLineCap.Flat, DashStyle = new DashStyle([dash / stroke, dash / stroke], 0),
            }, frame);
            drawing.DrawImage(image, new Rect(0, 0, side, side));
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        // Scale the arrow's hotspot along with the image so the drop point stays at its tip.
        using var bytes = new MemoryStream();
        bytes.Write([(byte)Math.Round(info.X * side / image.PixelWidth), 0,
            (byte)Math.Round(info.Y * side / image.PixelHeight), 0]);
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        png.Save(bytes);
        var handle = CreateIconFromResourceEx(bytes.GetBuffer(), (int)bytes.Length, false, 0x30000, size, size, 0);
        return handle.IsInvalid ? Cursors.Arrow : CursorInteropHelper.Create(handle);
    }

    private sealed class CursorHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => DestroyCursor(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int Icon, X, Y; public nint Mask, Color; }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint handle, out IconInfo info);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint bitmap);
    [DllImport("user32.dll")]
    private static extern CursorHandle CreateIconFromResourceEx(byte[] data, int length, bool icon, int version, int width, int height, int flags);
    [DllImport("user32.dll")]
    private static extern bool DestroyCursor(nint cursor);
}
