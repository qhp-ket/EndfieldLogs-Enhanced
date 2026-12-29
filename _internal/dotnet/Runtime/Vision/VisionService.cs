using System.Diagnostics;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.Vision;

public sealed record VisionTargets(IReadOnlyList<long> Windows, long? Foreground);
public sealed class VisionCaptureFrame(VisionPixels pixels, PixelArea client, long frameId, double receivedMono, long window, Action? release = null) : IDisposable
{
    public VisionPixels Pixels { get; } = pixels;
    public PixelArea Client { get; } = client;
    public long FrameId { get; } = frameId;
    public double ReceivedMono { get; } = receivedMono;
    public long Window { get; } = window;
    private Action? dispose = release;
    public void Dispose() => Interlocked.Exchange(ref dispose, null)?.Invoke();
}
public interface IVisionCaptureBackend : IDisposable
{
    VisionTargets Discover(string executable);
    void SetTarget(long? window);
    VisionCaptureFrame? AcquireLatest();
}
public sealed record VisionMember(int Slot, string CharacterKey, string DisplayName, bool IsLeader = false,
    int? Potential = null, string? BattleId = null)
{
    internal static VisionMember[] SceneMembers(EvidenceObject payload) =>
        TraceData.Rows(payload.Get("char_list")).Select(row =>
        {
            var slot = TraceData.Int(row.Get("squad_index"));
            return slot is { } index && index >= 0 && index < 4 ? new VisionMember((int)index, TraceData.Text(row.Get("templateid")), TraceData.Text(row.Get("display_name")), row.Get("is_leader") is EvidenceBoolean { Value: true },
                Potential: row.Get("potential_level") is EvidenceInteger rank && rank.Value > 0 && rank.Value <= 5 ? (int)rank.Value : null,
                BattleId: TraceData.Id(row.Get("battle_inst_id")) is { } battle ? TraceData.I(battle) : null) : null;
        }).OfType<VisionMember>().GroupBy(member => member.Slot).Select(group => group.Last()).ToArray();
}
public sealed record VisionPreview(byte[] Bgra, int Width, int Height, long Window);

/// <summary>Demand-driven visual worker with one capture owner and one latest result. No UI objects cross this boundary.</summary>
public sealed class VisionService(Func<IVisionCaptureBackend> factory, string executable, EvidenceValue? settings = null,
    IDisposable? captureResources = null) : IAsyncDisposable
{
    private readonly object gate = new();
    private VisionConfiguration config = VisionConfiguration.Normalize(settings);
    private Dictionary<int, VisionMember>? resolvedSquad;
    private string gameExecutable = executable;
    private bool enabled, previewEnabled, closed;
    private long revision;
    private CancellationTokenSource? stop;
    private Task? worker;
    private string stream = Guid.NewGuid().ToString("N");
    private long sequence;
    private EvidenceObject state = TraceData.Make(("status", "已停止"), ("frame_valid", false), ("slots", new EvidenceArray([])));
    private EvidenceObject? published;
    private Dictionary<int, VisionMember> identity = [];
    private HudModules modules = HudModules.Combo, moduleChanges;
    private HudCalibration calibration = HudCalibration.Empty;
    private double pauseStart, lastResume;
    private readonly HudMailbox mailbox = new();
    private EvidenceObject? comboPending;
    private bool comboDirty = true;
    public event Action? SnapshotAvailable;
    public string ChargeDiagnostics { get { lock (gate) return calibration.Diagnostics; } }
    public string Status { get { lock (gate) return TraceData.Text(state.Get("status")); } }
    internal void Calibrate(HudCalibration value)
    {
        lock (gate)
        {
            var excluded = calibration.PausedSeconds;
            if (value.Paused != calibration.Paused)
            {
                if (value.Paused) pauseStart = Mono();
                else { lastResume = Mono(); excluded += lastResume - pauseStart; }
            }
            calibration = excluded == 0 ? value : value with { PausedSeconds = excluded };
        }
    }
    // A fresh, bound HUD slot can precede the next ATB packet when the player switches operators.
    internal string? ActiveBattleId
    {
        get
        {
            lock (gate)
                return enabled && state.Get("hud_active") is EvidenceInteger slot &&
                    state.Get("published_mono") is EvidenceReal stamp && Mono() - stamp.Value < .5 &&
                    identity.TryGetValue((int)slot.Value, out var member) ? member.BattleId : null;
        }
    }
    public EvidenceObject[] TakeHud() { lock (gate) return mailbox.Drain(); }
    public void SetModules(HudModules requested)
    {
        lock (gate)
        {
            requested &= HudModules.Vision;
            if (modules == requested) return;
            // Enabling another window must not invalidate a running cooldown or a held charge.
            var changed = requested ^ modules;
            modules = requested;
            moduleChanges |= changed;
            if ((changed & HudModules.Combo) != 0)
            {
                comboPending = published = null; comboDirty = true;
                state = TraceData.Make(("status", enabled ? "等待新画面" : "已停止"), ("frame_valid", false), ("slots", new EvidenceArray([])));
            }
            foreach (var type in HudStreams.Names(changed)) mailbox.Forget(type);
        }
    }
    private void ResetReaders(bool keepAnonymous = false)
    {
        revision++; resolvedSquad = null; comboPending = published = null; comboDirty = true;
        if (!keepAnonymous) preview = null;
        mailbox.Reset();
        if (!keepAnonymous)
            state = TraceData.Make(("status", enabled ? "等待新画面" : "已停止"), ("frame_valid", false), ("slots", new EvidenceArray([])));
    }
    private Dictionary<int, VisionMember> Squad()
    {
        if (resolvedSquad is not null) return resolvedSquad;
        if (identity.Count == 0) return resolvedSquad = config.ManualMembers.ToDictionary(m => m.Slot);
        var result = new Dictionary<int, VisionMember>(identity);
        foreach (var manual in config.ManualMembers)
            if (manual.Potential.HasValue && result.TryGetValue(manual.Slot, out var live) &&
                live.CharacterKey == manual.CharacterKey && live.Potential is null)
                result[manual.Slot] = live with { Potential = manual.Potential };
        return resolvedSquad = result;
    }
    private VisionPreview? preview;
    private VisionTargets targets = new([], null);
    public bool Running { get { lock (gate) return worker is { IsCompleted: false }; } }
    public EvidenceObject State { get { lock (gate) return (EvidenceObject)EvidenceJson.Clone(state); } }
    public VisionTargets Targets { get { lock (gate) return new(targets.Windows.ToArray(), targets.Foreground); } }
    public void Configure(EvidenceValue value)
    { lock (gate) { ObjectDisposedException.ThrowIf(closed, this); config = VisionConfiguration.Normalize(value); ResetReaders(); } }
    public void SetGameExecutable(string path)
    { lock (gate) { if (gameExecutable == path) return; gameExecutable = path; identity = []; ResetReaders(); targets = new([], null); } }
    public void SetIdentity(IReadOnlyList<VisionMember> members)
    {
        lock (gate)
        {
            if (members.Count == identity.Count && members.All(m => identity.GetValueOrDefault(m.Slot) == m)) return;
            ResetReaders(keepAnonymous: identity.Count == 0 && config.ManualMembers.Count == 0);
            identity = members.ToDictionary(member => member.Slot);
        }
    }
    public void SetPreview(bool value) { lock (gate) { previewEnabled = value; if (!value) preview = null; } }
    public VisionPreview? TakePreview()
    { lock (gate) { var latest = preview; preview = null; return latest; } }

    public async Task SetEnabledAsync(bool value)
    {
        Task? stopping;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this); enabled = value;
            if (value && worker is null) { Start(); return; }
            if (value && worker is { IsCompleted: false } && stop?.IsCancellationRequested == false) return;
            if (value && worker?.IsCompleted == true) { worker = null; stop?.Dispose(); stop = null; Start(); return; }
            stop?.Cancel(); stopping = worker;
            if (stopping is not null) state = TraceData.Make(("status", "正在停止图像捕获"), ("frame_valid", false), ("slots", new EvidenceArray([])));
        }
        if (stopping is not null) await stopping.ConfigureAwait(false);
        lock (gate)
        {
            // A concurrent enable awaits this same worker; only its owner replaces it.
            if (!ReferenceEquals(worker, stopping)) return;
            worker = null; stop?.Dispose(); stop = null; identity = []; ResetReaders(); targets = new([], null);
            state = TraceData.Make(("status", "已停止"), ("frame_valid", false), ("slots", new EvidenceArray([])));
            if (enabled && !closed) Start();
        }
    }
    private void Start()
    {
        stop = new(); stream = Guid.NewGuid().ToString("N"); sequence = 0; ResetReaders();
        state = TraceData.Make(("status", "寻找游戏窗口"), ("frame_valid", false), ("slots", new EvidenceArray([])));
        var token = stop.Token; worker = Task.Run(() => RunAsync(token), CancellationToken.None);
    }
    private async Task RunAsync(CancellationToken token)
    {
        IVisionCaptureBackend? backend = null; VisionEngine engine = new(); HudAnalyzer hud = new(); long currentRevision = -1;
        long? window = null, processed = null; double? received = null; var discoveredAt = double.NegativeInfinity; var previewAt = double.NegativeInfinity; var valid = false;
        try
        {
            backend = factory();
            while (!token.IsCancellationRequested)
            {
                VisionConfiguration selected; string game; long version; bool showPreview; double resumed;
                HudModules demand, changed; Dictionary<int, VisionMember> squad; HudCalibration auxiliary;
                lock (gate)
                {
                    selected = config; game = gameExecutable; version = revision; showPreview = previewEnabled;
                    demand = modules; changed = moduleChanges; moduleChanges = HudModules.None;
                    squad = Squad(); auxiliary = calibration; resumed = lastResume;
                }
                if (currentRevision != version)
                {
                    engine = new(selected); hud = new(); currentRevision = version;
                    discoveredAt = double.NegativeInfinity; processed = null; received = null;
                }
                else if (changed != HudModules.None)
                {
                    if ((changed & HudModules.Combo) != 0) engine = new(selected);
                    hud.Reset(changed);
                }
                // Do not run even the "unreadable frame" path through a paused menu. Keep the last
                // result and its age; the first post-resume frame must have been captured after resume.
                if (auxiliary.Paused) { await Task.Delay(100, token).ConfigureAwait(false); continue; }
                var now = Mono();
                if (now - discoveredAt >= .5)
                {
                    discoveredAt = now; var discovered = backend.Discover(game);
                    lock (gate) if (version == revision && !token.IsCancellationRequested) targets = new(discovered.Windows.ToArray(), discovered.Foreground);
                    var preferred = selected.TargetWindow <= long.MaxValue && discovered.Windows.Contains((long)selected.TargetWindow) ? (long?)selected.TargetWindow : null;
                    var next = preferred ?? discovered.Foreground ?? (discovered.Windows.Count == 0 ? null : discovered.Windows[0]);
                    if (next != window)
                    {
                        var switched = window != null;
                        backend.SetTarget(next); window = next; engine = new(selected); hud = new(); processed = null; received = null;
                        lock (gate) if (revision == version)
                        {
                            if (switched) { identity = []; resolvedSquad = null; squad = Squad(); auxiliary = HudCalibration.Empty with { PausedSeconds = auxiliary.PausedSeconds }; }
                            preview = null; published = comboPending = null; mailbox.Reset();
                        }
                    }
                }
                var gameTime = now - auxiliary.PausedSeconds;
                var began = Mono(); EvidenceObject? result = null; HudResult? extra = null;
                var combo = (demand & HudModules.Combo) != 0;
                var extended = (demand & (HudModules.Ultimate | HudModules.Resources)) != 0;
                using (var frame = window is null ? null : backend.AcquireLatest())
                {
                    if (frame is not null && frame.Window == window && frame.ReceivedMono >= resumed)
                    {
                        received = frame.ReceivedMono;
                        if (frame.FrameId != processed && now - frame.ReceivedMono <= 1)
                        {
                            processed = frame.FrameId;
                            var area = VisionLayout.GameArea(frame.Pixels, frame.Client);
                            if (combo) result = engine.AnalyzeArea(frame.Pixels, area, gameTime, frame.FrameId);
                            if (extended) extra = hud.Analyze(frame.Pixels, area, gameTime, frame.ReceivedMono, selected.Layout, demand, squad, auxiliary);
                            if (showPreview && now - previewAt > .25)
                            {
                                previewAt = now;
                                var thumbnail = MakePreview(frame.Pixels, area, window.Value);
                                lock (gate) if (version == revision && previewEnabled && !token.IsCancellationRequested) preview = thumbnail;
                            }
                        }
                    }
                }
                if (window is null || now - resumed > 1 && (received is null || now - received > 1))
                {
                    var reason = window is null ? "等待游戏窗口" : "画面未更新";
                    result = combo ? engine.Invalid(gameTime, reason) : TraceData.Make(("frame_valid", false), ("status", reason));
                    if (extended) extra = hud.Read(null, gameTime, 0, demand, squad, auxiliary);
                }
                if (result is not null || extra is not null)
                {
                    valid = result?.Get("frame_valid") is EvidenceBoolean { Value: true } || extra?.Visible == true;
                    var fields = (result ?? TraceData.Make(("frame_valid", valid), ("status", valid ? "识别中" : "等待可见的游戏 HUD"))).Fields.ToDictionary();
                    if (extra?.Visible == true && fields["frame_valid"] is EvidenceBoolean { Value: false })
                        fields["status"] = new EvidenceText("扩展识别中 · 连携待校准");
                    if (extra is not null)
                    {
                        fields["hud_layout"] = TraceData.Value(extra.Layout);
                        fields["hud_active"] = TraceData.Value(extra.Active);
                    }
                    var publishedMono = Mono();
                    fields["published_mono"] = new EvidenceReal(publishedMono); fields["processing_ms"] = new EvidenceReal((publishedMono - began) * 1000);
                    fields["target_hwnd"] = window is null ? EvidenceNull.Value : new EvidenceInteger(window.Value);
                    fields["capture_to_publish_ms"] = received is null ? EvidenceNull.Value : new EvidenceReal((publishedMono - received.Value) * 1000);
                    bool notify = false;
                    lock (gate) if (version == revision && !calibration.Paused && lastResume == resumed && moduleChanges == HudModules.None && !token.IsCancellationRequested)
                    {
                        state = new(fields);
                        if (combo) notify = QueueCombo();
                        if (extra?.Ultimate is { } ultimate) notify |= mailbox.Post(HudStreams.Ultimate, ultimate);
                        if (extra?.Resources is { } resources) notify |= mailbox.Post(HudStreams.Resources, resources);
                    }
                    if (notify) SnapshotAvailable?.Invoke();
                }
                await Task.Delay(window is null ? 500 : valid || showPreview ? 50 : 100, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            var value = engine.Invalid(Mono(), "图像捕获不可用：" + error.Message).Fields.ToDictionary(); value["target_hwnd"] = window is null ? EvidenceNull.Value : new EvidenceInteger(window.Value);
            lock (gate) if (!token.IsCancellationRequested)
            {
                state = new(value); comboDirty = true;
                var cleared = new HudAnalyzer().Read(null, Mono(), 0, modules, Squad(), HudCalibration.Empty);
                if (cleared.Ultimate is { } ultimate) mailbox.Post(HudStreams.Ultimate, ultimate);
                if (cleared.Resources is { } resources) mailbox.Post(HudStreams.Resources, resources);
            }
            if (!token.IsCancellationRequested) SnapshotAvailable?.Invoke();
        }
        finally
        {
            try { backend?.Dispose(); }
            catch (Exception error)
            { lock (gate) state = engine.Invalid(Mono(), "图像捕获资源释放失败：" + error.Message); }
        }
    }
    private static double Mono() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private static VisionPreview MakePreview(VisionPixels pixels, PixelArea area, long window)
    {
        var scale = Math.Min(960.0 / area.Width, 540.0 / area.Height); var width = Math.Max(1, (int)Math.Round(area.Width * scale)); var height = Math.Max(1, (int)Math.Round(area.Height * scale));
        byte[] bytes = new byte[checked(width * height * 4)];
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            // Preview is presentation only; the recognizer always reads the original frame ROI.
            var sx = area.X + Math.Min(area.Width - 1, (int)(x / scale)); var sy = area.Y + Math.Min(area.Height - 1, (int)(y / scale)); var offset = (y * width + x) * 4;
            for (var c = 0; c < 3; c++) bytes[offset + c] = pixels.At(sx, sy, c); bytes[offset + 3] = 255;
        }
        return new(bytes, width, height, window);
    }
    public EvidenceObject? TakeSnapshot()
    {
        lock (gate)
        {
            if (stop?.IsCancellationRequested == true || (modules & HudModules.Combo) == 0) return null;
            if (comboDirty) QueueCombo();
            var result = comboPending; comboPending = null; return result;
        }
    }
    private bool QueueCombo()
    {
        comboDirty = false;
        var squad = Squad();
        var values = state.Fields.ToDictionary();
        var slots = TraceData.Rows(state.Get("slots")).Select(row =>
        {
            var item = row.Fields.ToDictionary(); var index = (int)(TraceData.Int(row.Get("slot")) ?? -1);
            if (squad.TryGetValue(index, out var member)) { item["character_key"] = new EvidenceText(member.CharacterKey); item["display_name"] = new EvidenceText(member.DisplayName); }
            return new EvidenceObject(item);
        }).ToArray();
        values["slots"] = new EvidenceArray(slots);
        var content = values.Where(pair => pair.Key is not ("published_mono" or "processing_ms" or "capture_to_publish_ms" or "slots" or "diagnostics" or "hud_layout" or "hud_active")).ToDictionary();
        content["slots"] = new EvidenceArray(slots.Select(row =>
        {
            var item = row.Fields.ToDictionary();
            item["progress"] = TraceData.Float(row.Get("progress")) is { } progress ? new EvidenceReal(PythonDecimalRounding.Round(progress, 3)) : EvidenceNull.Value;
            // Compare at the displayed hundredth of a second, while keeping the original estimate in the snapshot.
            item["estimated_remaining_ms"] = TraceData.Float(row.Get("estimated_remaining_ms")) is { } estimate ? new EvidenceReal(Math.Round(estimate / 10) * 10) : EvidenceNull.Value;
            return new EvidenceObject(item);
        }).ToArray());
        var current = new EvidenceObject(content); if (published is not null && EvidenceJson.PythonEquals(current, published)) return false;
        published = (EvidenceObject)EvidenceJson.Clone(current); values.Remove("diagnostics"); values.Remove("hud_layout"); values.Remove("hud_active");
        comboPending = TraceData.Make(("type", "combo_snapshot"), ("schema_version", 2), ("stream_id", stream), ("epoch", mailbox.Epoch), ("sequence", ++sequence), ("snapshot", new EvidenceObject(values)), ("source", "vision"));
        return true;
    }
    public async ValueTask DisposeAsync()
    {
        Task? stopping;
        lock (gate) { if (closed) return; closed = true; enabled = false; stop?.Cancel(); stopping = worker; }
        try
        {
            if (stopping is not null) await stopping.ConfigureAwait(false);
            lock (gate)
            {
                worker = null; stop?.Dispose(); stop = null; identity = []; ResetReaders(); targets = new([], null);
                state = TraceData.Make(("status", "已停止"), ("frame_valid", false), ("slots", new EvidenceArray([])));
            }
        }
        finally { captureResources?.Dispose(); }
    }
}
