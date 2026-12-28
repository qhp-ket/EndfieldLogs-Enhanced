using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.Vision;

internal sealed record HudResult(EvidenceObject? Ultimate, EvidenceObject? Resources, string? Layout, int? Active, bool Visible);

// The capture worker owns the tracks. They never retain a pixel buffer or enter a battle report.
internal sealed class HudAnalyzer
{
    private ChargeTrack[] charges = [new(), new(), new(), new()];
    private readonly Dictionary<(int Slot, string Id), ResourceTrack> counters = [];
    private PixelArea? geometry;
    private string? layout;
    private int buttonOffset;

    public void Reset(HudModules changed)
    {
        if ((changed & HudModules.Ultimate) != 0) charges = [new(), new(), new(), new()];
        if ((changed & HudModules.Resources) != 0) counters.Clear();
    }

    public HudResult Analyze(VisionPixels pixels, PixelArea area, double now, double received, string mode,
        HudModules modules, IReadOnlyDictionary<int, VisionMember> squad, HudCalibration calibration)
    {
        var needsDial = (modules & HudModules.Ultimate) != 0;
        var needsCounters = (modules & HudModules.Resources) != 0 && squad.Values.Any(m =>
            ResourceIcons.Supported(m.CharacterKey) || HudTimers.SkillDuration(m.CharacterKey) != null ||
            HudTimers.BaseDuration(m.CharacterKey) != null);
        var frame = needsDial || needsCounters ? HudFrame.Locate(pixels, area, mode, needsDial) : null;
        if (geometry != area || frame is not null && (layout != frame.Layout || buttonOffset != frame.ButtonOffset))
        {
            // The gamepad shoulder button changes the panel layout, not the charge of a squad member.
            Reset(geometry != area ? HudModules.Vision : HudModules.Resources);
            geometry = area; layout = frame?.Layout;
            buttonOffset = frame?.ButtonOffset ?? 0;
        }
        // The bottom skill row or a duration bar may remain visible after the squad rail has disappeared.
        // Do not infer control, portrait counters or charge from these local anchors.
        HudSpace? timerView = null;
        if (frame is null && needsCounters && area.Width >= 480 && area.Height >= 270)
            timerView = new(pixels, area, Math.Min(area.Width / 3840d, area.Height / 2160d));
        return Read(frame, now, received, modules, squad, calibration, timerView, mode);
    }

    public HudResult Read(HudFrame? frame, double now, double received, HudModules modules,
        IReadOnlyDictionary<int, VisionMember> squad, HudCalibration calibration,
        HudSpace? timerView = null, string mode = "auto")
    {
        EvidenceObject? ultimates = null, resources = null;
        bool visible = false;
        if ((modules & HudModules.Ultimate) != 0)
        {
            EvidenceObject[] slots = new EvidenceObject[4];
            for (int i = 0; i < 4; i++)
            {
                var dial = frame?.Dials[i];
                slots[i] = charges[i].Read(i, squad.GetValueOrDefault(i), dial, now, received, calibration, panelMissing: frame == null);
                visible |= dial.HasValue;
            }
            ultimates = TraceData.Make(("slots", slots), ("layout", layout));
        }
        if ((modules & HudModules.Resources) != 0)
        {
            List<EvidenceObject> rows = [];
            List<CounterValue> icons = [];
            var view = frame?.View ?? timerView;
            var controls = frame?.Panel.Layout ?? ((layout ?? mode) switch
            {
                "gamepad" => HudLayout.Gamepad, "gamepad_expanded" => HudLayout.Expanded, _ => HudLayout.Keyboard,
            });
            LastingUltimate? lasting = view is { } hud && squad.Values.Any(m => HudTimers.BaseDuration(m.CharacterKey) != null)
                ? HudTimers.Ultimate(hud) : null;
            for (int slot = 0; slot < 4; slot++)
            {
                if (!squad.TryGetValue(slot, out var member)) continue;
                var key = member.CharacterKey;
                var front = frame?.Panel.Active == slot;
                var canRead = front || frame?.Panel is { Active: not null, InCombat: true, Layout: HudLayout.Keyboard };
                if (ResourceIcons.Supported(key))
                {
                    icons.Clear();
                    new ResourceIcons(frame?.View ?? default, front ? null : slot).Read(key, canRead, icons);
                    foreach (var item in icons)
                    {
                        rows.Add(Track(slot, item.Id).Read(member, item, now, panelMissing: frame == null));
                        visible |= item.Value.HasValue;
                    }
                }
                if (HudTimers.SkillDuration(key) is double duration)
                {
                    var button = slot + buttonOffset;
                    var timer = button < 4 && view is { } buttons ? HudTimers.Skill(buttons, controls, button, key) : null;
                    rows.Add(Track(slot, "skill").Timer(member, "skill", key == "chr_0036_jsspsi" ? "战技记录" : "特殊战技",
                        timer is { Active: false } ? 0 : timer?.Fraction, duration, now, panelMissing: frame == null));
                    visible |= timer.HasValue;
                }
                if (HudTimers.BaseDuration(key) is double seconds)
                {
                    var fraction = lasting?.Key == key ? lasting?.Fraction : null;
                    rows.Add(Track(slot, "lasting").Timer(member, "lasting", "终结技持续", fraction, seconds, now, panelMissing: frame == null));
                    visible |= fraction.HasValue;
                }
            }
            resources = TraceData.Make(("rows", rows), ("layout", layout), ("active", frame?.Panel.Active));
        }
        return new(ultimates, resources, layout, frame?.Panel.Active, visible);
    }

    private ResourceTrack Track(int slot, string id)
    {
        if (!counters.TryGetValue((slot, id), out var track)) counters.Add((slot, id), track = new());
        return track;
    }
}
