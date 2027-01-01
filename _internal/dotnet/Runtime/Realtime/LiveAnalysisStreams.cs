using EndfieldLogs.Core.Events;
using System.Threading.Channels;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Resources;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Realtime;
using EndfieldLogs.Core.Reporting;

namespace EndfieldLogs.Runtime.Realtime;

/// <summary>A bounded observer mailbox: one ordered clear and the latest result. Reading transfers ownership.</summary>
public sealed class LiveAnalysisSubscription : IDisposable
{
    private readonly object gate = new();
    private readonly Channel<bool> changed = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly List<LiveSnapshotFrame> pending = [];
    private Action? postReady;
    private readonly Action<LiveAnalysisSubscription> remove;
    private bool disposed;
    private string? streamId;
    private long sequence = -1;
    internal AttributionViews Views { get; init; }

    internal LiveAnalysisSubscription(Action<LiveAnalysisSubscription> remove)
    { this.remove = remove; }

    internal void Offer(LiveSnapshotFrame frame)
    {
        Action? notify;
        lock (gate)
        {
            if (disposed) return;
            if (streamId == frame.StreamId && frame.Sequence <= sequence) return;
            notify = pending.Count == 0 ? postReady : null;
            streamId = frame.StreamId; sequence = frame.Sequence;
            if (frame.Snapshot is null) { pending.Clear(); pending.Add(frame); }
            else if (pending.Count > 0 && pending[^1].Snapshot is not null) pending[^1] = frame;
            else pending.Add(frame);
            if (postReady is null) changed.Writer.TryWrite(true);
        }
        notify?.Invoke();
    }

    // The UI is the sole reader in this mode. Queue only on empty -> nonempty so
    // a busy dispatcher keeps the ordered clear and the latest summary, not a backlog.
    internal void DispatchTo(SynchronizationContext owner, Action<LiveSnapshotFrame> receive)
    {
        void Drain(object? _)
        {
            LiveSnapshotFrame first;
            LiveSnapshotFrame? latest;
            lock (gate)
            {
                if (disposed || pending.Count == 0) return;
                first = pending[0];
                latest = pending.Count == 2 ? pending[1] : null;
                pending.Clear();
            }
            receive(Detach(first));
            if (latest is not null) receive(Detach(latest));
        }
        SendOrPostCallback drain = Drain;
        void Post() => owner.Post(drain, null);
        lock (gate)
        {
            if (disposed) return;
            postReady = Post;
            if (pending.Count == 0) return;
        }
        Post();
    }

    private static LiveSnapshotFrame Detach(LiveSnapshotFrame frame) => frame.Snapshot is null ? frame
        : frame with { Snapshot = (EvidenceObject)EvidenceJson.Clone(frame.Snapshot) };

    public bool TryRead(out LiveSnapshotFrame? frame)
    {
        lock (gate)
        {
            frame = null;
            if (pending.Count == 0) return false;
            var next = pending[0]; pending.RemoveAt(0);
            frame = Detach(next);
            return true;
        }
    }

    public async ValueTask<LiveSnapshotFrame?> ReadAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryRead(out var frame)) return frame;
            if (!await changed.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) return null;
            while (changed.Reader.TryRead(out _)) { }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true; postReady = null; pending.Clear(); changed.Writer.TryComplete();
        }
        remove(this);
    }

    internal void Complete()
    {
        lock (gate) { disposed = true; postReady = null; changed.Writer.TryComplete(); }
    }
}

/// <summary>One summary calculator serves every local and remote attribution view.</summary>
public sealed class LiveAnalysisStreams : IDisposable
{
    private readonly object gate = new();
    private readonly LiveBattleSession session;
    private readonly LiveSnapshotPublisher publisher;
    private readonly Channel<bool> wakeups = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly HashSet<LiveAnalysisSubscription> subscribers = [];
    private bool running, disposed;
    private ResourceWeights? profile;
    private AttributionViews localDemand;
    private ResourceWeights preferences = new();

    public LiveAnalysisStreams(Func<LiveBattleSession> createSession, TimeSpan? summaryInterval = null)
        : this(_ => createSession(), null, summaryInterval) { }

    internal LiveAnalysisStreams(Func<Func<ResourceWeights?>, LiveBattleSession> createSession,
        ResourceWeights? initial, TimeSpan? summaryInterval = null)
    {
        profile = initial;
        localDemand = initial?.Views ?? AttributionViews.Ordinary;
        if (initial != null) preferences = initial;
        session = createSession(() => { lock (gate) return profile; });
        publisher = new(session, summaryInterval ?? TimeSpan.FromMilliseconds(100));
    }

    public static LiveAnalysisStreams Create(ResourceFiles files, DateOnly referenceDate, TimeZoneInfo? timeZone = null, bool resourceAttribution = false,
        ResourceWeights? weights = null)
    {
        LiveBattleSession Session(Func<ResourceWeights?> demand)
        {
            LiveBattleEngine Engine() => new(BattleIngestionResources.Load(files, trackResources: true),
                BattleReportAnalysis.LoadLive(files, timeZone, retainResourceEvidence: true),
                referenceDate, timeZone, demand);
            return new(() => Engine().Summary, eventCalculatorFactory: () => Engine().SummaryEvents);
        }
        return new(Session, resourceAttribution ? weights ?? new() : null) { preferences = weights ?? new() };
    }

    public void SetResourceAttribution(ResourceWeights? next, ResourceWeights? defaults = null)
    {
        lock (gate)
        {
            if (disposed) return;
            localDemand = next?.Views ?? AttributionViews.Ordinary;
            preferences = next ?? defaults ?? preferences;
            RefreshDemand();
        }
    }

    private void RefreshDemand()
    {
        var views = localDemand;
        foreach (var item in subscribers) views |= item.Views;
        var next = views == AttributionViews.Ordinary ? null : preferences with { Views = views };
        if (profile == next) return;
        publisher.Recalculate();
        profile = next;
    }

    public LiveSessionState State() => session.State;
    public LiveSnapshotFrame Current() => publisher.Current;

    public LiveAnalysisSubscription Subscribe(AttributionViews views = AttributionViews.Ordinary)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            LiveAnalysisSubscription subscription = new(Remove) { Views = views };
            subscribers.Add(subscription);
            if (subscription.Views != AttributionViews.Ordinary) RefreshDemand();
            subscription.Offer(publisher.Current);
            publisher.RequestCurrent(); wakeups.Writer.TryWrite(true);
            return subscription;
        }
    }

    private void Remove(LiveAnalysisSubscription subscription)
    {
        lock (gate)
        {
            subscribers.Remove(subscription);
            if (!disposed && subscription.Views != AttributionViews.Ordinary) RefreshDemand();
            wakeups.Writer.TryWrite(true);
        }
    }

    public void FeedLine(string line)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            publisher.FeedLine(line);
        }
    }

    public void FeedEvent(BattleEvent item)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            publisher.FeedEvent(item);
        }
    }

    public void FeedEvents(IReadOnlyList<BattleEvent> items)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            publisher.FeedEvents(items);
        }
    }

    public void Reset(bool newStream = false)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            publisher.Reset(newStream);
        }
    }

    private bool Required() { lock (gate) return subscribers.Count != 0; }

    private void Distribute(LiveSnapshotFrame? frame)
    {
        if (frame is null) return;
        lock (gate)
        {
            if (!publisher.IsCurrent(frame)) return;
            foreach (var subscription in subscribers) subscription.Offer(frame);
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (running) throw new InvalidOperationException("Analysis streams can only run once");
            running = true;
        }
        while (true)
        {
            while (!Required())
            {
                await session.ReleaseCalculatorAsync(cancellationToken).ConfigureAwait(false);
                await wakeups.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            // Demand changes must wake this wait too, to release an idle calculator after the last observer leaves.
            using var wake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var pending = publisher.WaitForPendingAsync(wake.Token);
            var demand = wakeups.Reader.ReadAsync(wake.Token).AsTask();
            await Task.WhenAny(pending, demand).ConfigureAwait(false);
            wake.Cancel();
            try { await Task.WhenAll(pending, demand).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
            cancellationToken.ThrowIfCancellationRequested();
            if (Required())
                Distribute(await publisher.PublishPendingAsync(cancellationToken).ConfigureAwait(false));
        }
    }

    public async Task FlushPendingAsync(CancellationToken cancellationToken = default)
    {
        if (Required()) Distribute(await publisher.PublishPendingAsync(cancellationToken).ConfigureAwait(false));
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            foreach (var subscription in subscribers) subscription.Complete();
            subscribers.Clear();
            publisher.Dispose();
            wakeups.Writer.TryComplete();
        }
    }
}
