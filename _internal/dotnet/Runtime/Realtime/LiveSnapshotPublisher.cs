using EndfieldLogs.Core.Events;
using System.Globalization;
using System.Threading.Channels;
using System.Text.RegularExpressions;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Core.Ingestion;

namespace EndfieldLogs.Runtime.Realtime;

public sealed record LiveSnapshotFrame(string Type, string StreamId, long Sequence, long SourceGeneration,
    long SourceRevision, EvidenceObject? Snapshot)
{
    public int SchemaVersion => 1;

    public EvidenceObject ToEvidence() => new(new Dictionary<string, EvidenceValue>(StringComparer.Ordinal)
    {
        ["type"] = new EvidenceText(Type), ["schema_version"] = new EvidenceInteger(SchemaVersion),
        ["stream_id"] = new EvidenceText(StreamId), ["sequence"] = new EvidenceInteger(Sequence),
        ["source_generation"] = new EvidenceInteger(SourceGeneration), ["source_revision"] = new EvidenceInteger(SourceRevision),
        ["snapshot"] = Snapshot is null ? EvidenceNull.Value : EvidenceJson.Clone(Snapshot),
    });
}

/// <summary>Completion-driven publication with an ordered clear frame and one calculator. Owns its session.</summary>
public sealed class LiveSnapshotPublisher : IDisposable
{
    private readonly object gate = new();
    private readonly LiveBattleSession session;
    private readonly TimeProvider time;
    private readonly TimeSpan minimumInterval;
    private readonly SemaphoreSlim publicationGate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Channel<bool> changed = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = false });
    private LiveSnapshotFrame message;
    private bool holdingResult;
    private Func<EvidenceObject>? heldProjection;
    private List<(BattleEvent? Event, string? Line)>? nextScene;
    private bool clearPending = true, pending, disposed;
    private long generation, revisionBase, policyRevision;
    private long? lastStarted;
    private double lastAnalysisMs;

    public LiveSnapshotPublisher(LiveBattleSession session, TimeSpan? minimumInterval = null,
        TimeProvider? timeProvider = null)
    {
        this.session = session;
        this.time = timeProvider ?? TimeProvider.System;
        this.minimumInterval = minimumInterval ?? TimeSpan.FromMilliseconds(100);
        message = new("analysis_summary", Guid.NewGuid().ToString(), 0, 0, 0, null);
        revisionBase = session.State.Revision;
    }

    public double LastAnalysisMs { get { lock (gate) return lastAnalysisMs; } }
    public LiveSessionState SessionState => session.State;
    public LiveSnapshotFrame Current { get { lock (gate) return Copy(message); } }
    public bool IsCurrent(LiveSnapshotFrame frame) { lock (gate) return frame.StreamId == message.StreamId && frame.Sequence == message.Sequence; }

    public void FeedLine(string line)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Regex.IsMatch(line, @"\bGAME_TIMER_RESET\b")) ResetScene(TraceFields.Token(line, "source"));
            else
            {
                if (holdingResult || nextScene != null)
                {
                    if (Regex.IsMatch(line, @"\b(?:GAME_TIMER_START|OFFICIAL_TIMER_START|HP_V2\s+#\d+)\b")) Resume();
                    else if (nextScene != null) { nextScene.Add((null, line)); return; }
                }
                session.FeedLine(line);
                if (!holdingResult) pending = true;
            }
            changed.Writer.TryWrite(true);
        }
    }

    public void FeedEvent(BattleEvent item)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Accept(item);
            changed.Writer.TryWrite(true);
        }
    }

    /// <summary>Publish only after a complete business group has entered the session.</summary>
    public void FeedEvents(IReadOnlyList<BattleEvent> items)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            // Keep the common, uninterrupted group atomic to an already
            // scheduled calculation as well as to other producers.
            var start = 0;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!holdingResult && nextScene == null && !(item.Type == "battle_timer"
                    && item.Data.Get("phase") is EvidenceText { Value: "reset" })) continue;
                if (i > start) session.FeedEvents(Segment(start, i));
                Accept(item);
                start = i + 1;
            }
            if (start < items.Count)
            {
                session.FeedEvents(start == 0 ? items : Segment(start, items.Count));
                pending = true;
            }
            IEnumerable<BattleEvent> Segment(int from, int to)
            {
                for (var i = from; i < to; i++) yield return items[i];
            }
            if (items.Count > 0) changed.Writer.TryWrite(true);
        }
    }

    private void Accept(BattleEvent item)
    {
        if (item.Type == "battle_timer" && item.Data.Get("phase") is EvidenceText { Value: "reset" })
        {
            ResetScene((item.Data.Get("source") as EvidenceText)?.Value);
            return;
        }
        if (holdingResult || nextScene != null)
        {
            if (item.IsDamage || item.Type is "official_timer" or "battle_timer"
                && item.Data.Get("phase") is EvidenceText { Value: "start" }) Resume();
            else if (nextScene != null) { nextScene.Add((LiveBattleSession.CaptureEvent(item), null)); return; }
        }
        session.FeedEvent(item);
        if (!holdingResult) pending = true;
    }

    private void ResetScene(string? source)
    {
        if (source is not ("CS_ENTER_DUNGEON" or "CS_SCENE_LOAD_FINISH"
            or "SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST" or "SC_GAME_MECHANICS_SYNC_RESTART_GAME_INST"))
        {
            ResetCore(false);
            return;
        }
        var state = session.State;
        if (state.HitCount > 0 && (state.Dirty || state.SourceRevision - revisionBase > message.SourceRevision))
        {
            // The last hit and the scene reset can arrive in one packet.
            // Finish it on the normal publication worker, never on capture.
            nextScene = [];
            pending = true;
            return;
        }
        ResetCore(false, (holdingResult || state.HitCount > 0) && message.Snapshot != null);
    }

    private void Resume()
    {
        if (nextScene != null) Transition(false);
        if (!holdingResult) return;
        holdingResult = false;
        heldProjection = null;
        message = message with { Sequence = message.Sequence + 1, Snapshot = null };
        clearPending = true;
        lastStarted = null;
    }

    private void Transition(bool keep)
    {
        var context = nextScene!;
        ResetCore(false, keep);
        foreach (var (item, line) in context)
            if (item != null) session.FeedEvent(item);
            else session.FeedLine(line!);
    }

    public void Reset(bool newStream = false)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ResetCore(newStream);
            changed.Writer.TryWrite(true);
        }
    }

    private void ResetCore(bool newStream, bool keep = false)
    {
        nextScene = null;
        var final = session.ResetForScene();
        pending = keep && holdingResult && pending;
        heldProjection = !keep ? null : holdingResult ? heldProjection : final;
        holdingResult = keep;
        revisionBase = session.State.Revision;
        generation++;
        clearPending = true;
        message = new(message.Type, newStream ? Guid.NewGuid().ToString() : message.StreamId,
            newStream ? 0 : message.Sequence + 1, generation, 0, keep ? message.Snapshot : null);
    }

    internal void Recalculate()
    {
        lock (gate)
        {
            policyRevision++;
            if (holdingResult ? heldProjection == null : !session.ChangePolicy()) return;
            pending = true;
            lastStarted = null;
            changed.Writer.TryWrite(true);
        }
    }

    public void RequestCurrent()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (holdingResult) clearPending = true;
            else pending = true;
            changed.Writer.TryWrite(true);
        }
    }

    public async Task WaitForPendingAsync(CancellationToken cancellationToken = default)
    {
        using var linked = Link(cancellationToken);
        while (true)
        {
            lock (gate)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (clearPending || pending) return;
            }
            if (!await changed.Reader.WaitToReadAsync(linked.Token).ConfigureAwait(false)) return;
            while (changed.Reader.TryRead(out _)) { }
        }
    }

    public async Task<LiveSnapshotFrame?> PublishPendingAsync(CancellationToken cancellationToken = default)
    {
        using var linked = Link(cancellationToken);
        await publicationGate.WaitAsync(linked.Token).ConfigureAwait(false);
        long capturedGeneration = -1;
        try
        {
            TimeSpan delay;
            lock (gate)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (clearPending) { clearPending = false; return Copy(message); }
                if (!pending) return null;
                delay = lastStarted is { } started ? minimumInterval - time.GetElapsedTime(started) : TimeSpan.Zero;
            }
            if (delay > TimeSpan.Zero) await Task.Delay(delay, time, linked.Token).ConfigureAwait(false);
            long startedAt, capturedPolicy;
            Func<EvidenceObject>? project;
            lock (gate)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (clearPending) { clearPending = false; return Copy(message); }
                pending = false;
                capturedGeneration = generation;
                capturedPolicy = policyRevision;
                project = heldProjection;
                lastStarted = startedAt = time.GetTimestamp();
            }
            EvidenceObject? result;
            try
            {
                result = project != null
                    ? await Task.Run(project, linked.Token).ConfigureAwait(false)
                    : await session.SnapshotAsync(cancellationToken: linked.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (project != null && error is not OperationCanceledException)
            {
                // A bad optional projection must not terminate the capture pump or erase the last score.
                lock (gate)
                    if (project == heldProjection && capturedPolicy == policyRevision) session.ReportProjectionError(error);
                return null;
            }
            var snapshot = result is null ? null : (EvidenceObject)TransportCopy(result);
            var source = session.State.SourceRevision;
            lock (gate)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (capturedPolicy != policyRevision || project != heldProjection) return null;
                // Another lobby transition may have kept exactly the same final ledger.
                if (capturedGeneration != generation && project == null) return null;
                if (project != null) session.ReportProjectionError(null);
                lastAnalysisMs = time.GetElapsedTime(startedAt).TotalMilliseconds;
                if (nextScene != null && !pending)
                {
                    if (snapshot != null) message = message with { Snapshot = snapshot };
                    Transition(message.Snapshot != null);
                    clearPending = false;
                    return Copy(message);
                }
                source = Math.Max(source - revisionBase, 0);
                if ((snapshot is null && message.Snapshot is null)
                    || (snapshot is not null && message.Snapshot is not null
                        && source == message.SourceRevision && EvidenceJson.PythonEquals(snapshot, message.Snapshot))) return null;
                message = new(message.Type, message.StreamId, message.Sequence + 1, generation, source, snapshot);
                return Copy(message);
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            lock (gate)
                if (!disposed && capturedGeneration == generation) { pending = true; changed.Writer.TryWrite(true); }
            throw;
        }
        finally { publicationGate.Release(); }
    }

    /// <summary>The sink chooses its own UI/transport dispatch. Awaiting delivery prevents an unbounded observer queue.</summary>
    public async Task RunAsync(Func<LiveSnapshotFrame, CancellationToken, ValueTask> deliver, CancellationToken cancellationToken = default)
    {
        using var linked = Link(cancellationToken);
        try
        {
            while (true)
            {
                await WaitForPendingAsync(linked.Token).ConfigureAwait(false);
                var frame = await PublishPendingAsync(linked.Token).ConfigureAwait(false);
                if (frame is not null) await deliver(frame, linked.Token).ConfigureAwait(false);
            }
        }
        catch (ObjectDisposedException) when (linked.IsCancellationRequested) { throw new OperationCanceledException(linked.Token); }
    }

    private CancellationTokenSource Link(CancellationToken token)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        }
    }

    private static LiveSnapshotFrame Copy(LiveSnapshotFrame frame) => frame with
        { Snapshot = frame.Snapshot is null ? null : (EvidenceObject)EvidenceJson.Clone(frame.Snapshot) };

    public static EvidenceValue TransportCopy(EvidenceValue value) => value switch
    {
        EvidenceInteger number when number.Value < -9_007_199_254_740_991L || number.Value > 9_007_199_254_740_991L
            => new EvidenceText(number.Value.ToString(CultureInfo.InvariantCulture)),
        EvidenceReal number when !double.IsFinite(number.Value) => EvidenceNull.Value,
        EvidenceArray array => new EvidenceArray(array.Items.Select(TransportCopy).ToArray()),
        EvidenceObject obj => new EvidenceObject(obj.Fields.ToDictionary(pair => pair.Key, pair => TransportCopy(pair.Value), StringComparer.Ordinal)),
        _ => value,
    };

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            generation++;
            nextScene = null;
            heldProjection = null;
            pending = clearPending = false;
            message = message with { Snapshot = null };
        }
        lifetime.Cancel();
        session.Dispose();
        changed.Writer.TryComplete();
        lifetime.Dispose();
    }
}
