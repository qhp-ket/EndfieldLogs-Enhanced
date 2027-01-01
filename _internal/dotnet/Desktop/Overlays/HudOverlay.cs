using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Overlays;

// A flash is edge-triggered. New windows, reconnected streams and held readings never synthesize an edge.
internal sealed class ReadyPulses
{
    private readonly Dictionary<int, (string Key, bool Armed, long? Start)> states = [];
    private const double Milliseconds = 360;
    public void Reset() => states.Clear();
    public bool Confirmed(int channel, string key) =>
        states.TryGetValue(channel, out var current) && current.Key == key && !current.Armed;
    public void Observe(int channel, string key, bool? full, long now, bool canRearm = true)
    {
        if (!full.HasValue) { states.Remove(channel); return; }
        states.TryGetValue(channel, out var old);
        if (!full.Value && !canRearm && old.Key == key && !old.Armed) return;
        var start = !full.Value || old.Key != key ? null : old.Armed ? now : old.Start;
        states[channel] = (key, !full.Value, start);
    }
    public double? Phase(int channel, long now)
    {
        if (!states.TryGetValue(channel, out var state) || state.Start is not long start) return null;
        var value = Stopwatch.GetElapsedTime(start, now).TotalMilliseconds / Milliseconds;
        return value is >= 0 and < 1 ? value : null;
    }
    public bool Active(long now)
    {
        foreach (var state in states.Values)
            if (state.Start is long start && Stopwatch.GetElapsedTime(start, now).TotalMilliseconds < Milliseconds) return true;
        return false;
    }
}

internal abstract class HudOverlay(string type, string streamType) : IOverlayModule
{
    protected readonly ReadyPulses Pulses = new();
    protected EvidenceObject Settings { get; private set; } = EvidenceView.Empty();
    protected EvidenceObject Theme { get; private set; } = EvidenceView.Empty();
    protected EvidenceObject Snapshot { get; private set; } = EvidenceView.Empty();
    private string stream = "";
    private EvidenceValue epoch = EvidenceNull.Value;
    public string Type => type;
    public bool Connected { get; set; } = true;
    public virtual bool Animating => Pulses.Active(Stopwatch.GetTimestamp());
    public virtual void ResetAnimation() => Pulses.Reset();
    public virtual void Configure(EvidenceObject settings, EvidenceObject theme)
    {
        Settings = settings; Theme = theme; ResetAnimation();
    }

    public bool Receive(EvidenceObject message)
    {
        if (message.Get("type") is not EvidenceText name || name.Value != streamType ||
            message.Get("snapshot") is not EvidenceObject next) return false;
        var id = EvidenceView.Text(message.Get("stream_id"));
        var reset = id != stream || !EvidenceJson.PythonEquals(epoch, message.Get("epoch")) ||
            EvidenceView.Text(next.Get("layout")) != EvidenceView.Text(Snapshot.Get("layout"));
        if (reset) { stream = id; epoch = message.Get("epoch"); ResetAnimation(); }
        else if (EvidenceJson.PythonEquals(next, Snapshot)) return false;
        Snapshot = next;
        if (Connected) Observe(Stopwatch.GetTimestamp());
        return true;
    }
    protected virtual void Observe(long stamp) { }
    protected EvidenceObject[] Slots()
    {
        var slots = Enumerable.Repeat(EvidenceView.Empty(), 4).ToArray();
        foreach (var row in EvidenceView.Rows(Snapshot.Get("slots")))
            if (row.Get("slot") is EvidenceInteger index && index.Value >= 0 && index.Value < 4)
                slots[(int)index.Value] = row;
        return slots;
    }
    protected static bool Flag(EvidenceObject row, string name) => row.Get(name) is EvidenceBoolean { Value: true };
    protected bool HideTitleBar => Flag(Settings, "_hide_title_bar");
    protected double Parameter(string key, double fallback) => OverlayDrawing.Parameter(Settings, key, fallback);
    protected static string Quality(string value) => value switch
    {
        "observed" => "实测", "estimated" => "画面估算", "held" => "沿用上次读数", _ => "暂无可靠读数",
    };

    public abstract OverlayLayout Measure(double dpi, double? width = null);
    public abstract void Draw(OverlayDrawContext context, Rect area, OverlayLayout layout, double dpi, AvatarCache avatars, double pixelScale);

    protected static void Header(OverlayDrawContext context, Rect area, OverlayPalette palette, double dpi, double height,
        string title, string subtitle)
    {
        if (palette.Industrial) OverlayDrawing.Industrial(context, area, height, borderless: palette.Borderless);
        if (height == 0) return;
        var primary = palette.Industrial ? OverlayDrawing.Brush("#feef00") : palette["foreground"];
        var secondary = palette.Industrial ? OverlayDrawing.Brush("#dde1e5") : palette["muted"];
        var titleWidth = OverlayDrawing.Measure(title, palette, dpi, 13, true).Width + 4;
        OverlayDrawing.Write(context, title, new(12, 0, titleWidth, height), palette, dpi, 13, primary, true);
        OverlayDrawing.Write(context, subtitle, new(titleWidth + 20, 0, Math.Max(1, area.Width - titleWidth - 53), height),
            palette, dpi, 11, secondary, align: TextAlignment.Right);
        if (!palette.Industrial)
            context.DrawLine(OverlayDrawing.Pen(OverlayDrawing.Alpha(palette["border"], .65), 1), new(12, height), new(area.Width - 12, height));
    }

    protected void Ring(OverlayDrawContext context, int channel, Rect icon, Brush color)
    {
        if (Pulses.Phase(channel, Stopwatch.GetTimestamp()) is not double progress) return;
        var radius = icon.Width / 2 + 1 + 7 * Math.Sqrt(progress);
        context.DrawEllipse(null, OverlayDrawing.Pen(OverlayDrawing.Alpha(color, 1 - progress), 3.5),
            new(icon.X + icon.Width / 2, icon.Y + icon.Height / 2), radius, radius);
    }

    protected void Sweep(OverlayDrawContext context, int channel, Rect area)
    {
        if (Pulses.Phase(channel, Stopwatch.GetTimestamp()) is not double progress) return;
        var left = area.X + area.Width * Math.Max(0, progress * 1.1 - .1);
        var right = area.X + area.Width * Math.Min(1, progress * 1.1 + .1);
        context.DrawRectangle(OverlayDrawing.Brush("#c8ffffff"), null, new(left, area.Y, right - left, area.Height));
    }
}
