using EndfieldLogs.Runtime.Events;
using EndfieldLogs.Core.Models;
using EndfieldLogs.Runtime.Sessions;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.Capture;

public sealed record CaptureFlowSnapshot(ServiceState State, FlowKey? Flow, string? SessionId, bool Live,
    string? ActivationReason, IReadOnlyDictionary<string, object?>? Session);

/// <summary>Serial owner of discovery buffers and one decoded flow. It never reopens capture handles after login.</summary>
public sealed class CaptureFlowSession(
    Func<FlowKey, Action<BattleLogEvent>, GameSessionPipeline> createSession,
    TraceRecording recording, Action resetAnalysis, Action<BattleLogEvent>? onEvent = null,
    Func<long>? clock = null, Action? onSessionClosed = null)
{
    private sealed class DiscoveryBuffer
    {
        public readonly Queue<CapturedPacket> Packets = new();
        // The submitted prefix shrinks as older packets leave the bounded queue.
        public int Submitted;
    }

    private readonly Dictionary<FlowKey, DiscoveryBuffer> pending = [];
    private GameSessionPipeline? session;
    private FlowKey? active;
    private (FlowKey Flow, string Reason)? previousFlow;
    private string? activationReason;
    private ServiceState state = ServiceState.WaitingGame;
    public ServiceState State => state;
    public string? SessionId => session?.SessionId;
    public CaptureFlowSnapshot Snapshot => new(state, active, session?.SessionId, session?.IsLive == true,
        activationReason, session?.Status());

    public void Initialize(GameProcessObservation observation) => state = observation.Running ? ServiceState.WaitingRestart : ServiceState.WaitingGame;

    public void Observe(GameProcessObservation observation)
    {
        if (state == ServiceState.WaitingRestart)
        {
            if (!observation.Running) state = ServiceState.WaitingGame;
            return;
        }
        if (!observation.Running) { Reset("process_not_observed"); state = ServiceState.WaitingGame; return; }
        if (observation.Flow is null) { if (active is not null) Reset("flow_not_observed"); state = ServiceState.WaitingConnection; return; }
        if (active != observation.Flow) Activate(observation.Flow);
        state = session?.IsLive == true ? ServiceState.Live : ServiceState.WaitingHandshake;
    }

    public void Process(CapturedPacket packet)
    {
        if (state == ServiceState.WaitingRestart) return;
        var flow = Normalize(packet);
        if (flow is null) return;
        if (!pending.TryGetValue(flow, out var buffer)) pending[flow] = buffer = new();
        var packets = buffer.Packets;
        if (packets.Count == 8192)
        {
            packets.Dequeue();
            if (buffer.Submitted > 0) buffer.Submitted--;
        }
        packets.Enqueue(packet);
        if (active == flow && session is not null)
        {
            session.ProcessPacket(packet);
            buffer.Submitted = packets.Count;
            if (session.IsLive) state = ServiceState.Live;
        }
    }

    public static FlowKey? Normalize(CapturedPacket packet) => packet.Src.Port == 30000 ? new(packet.Dst, packet.Src)
        : packet.Dst.Port == 30000 ? new(packet.Src, packet.Dst) : null;

    private void Activate(FlowKey flow)
    {
        var buffer = pending.GetValueOrDefault(flow);
        var replay = buffer?.Packets.OrderBy(packet => packet.Src == flow.Client ? 0 : 1)
            .ThenBy(packet => packet.Seq).ThenBy(packet => packet.TimestampMs).ToArray() ?? [];
        if (active is not null || session is not null) Reset("flow_changed");
        active = flow;
        activationReason = replay.Any(packet => packet.Src == flow.Client) && replay.Any(packet => packet.Src == flow.Server)
            ? "buffered_bidirectional_payload" : "process_connection_fallback";
        session = createSession(flow, value => { recording.Handle(value); onEvent?.Invoke(value); });
        var start = replay.Length > 0 ? replay.Min(packet => packet.TimestampMs) : clock?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        recording.BeginSession(start, previousFlow is { } previous
            ? new CaptureTransition(previous.Reason, previous.Flow == flow, replay.Length, buffer?.Submitted ?? 0) : null);
        previousFlow = null;
        foreach (var packet in replay) session.ProcessPacket(packet);
        if (buffer != null) buffer.Submitted = replay.Length;
    }

    public void Reset() => Reset("capture_reset");

    private void Reset(string reason)
    {
        if (active != null) previousFlow = (active, reason);
        var previous = session;
        try
        {
            if (active is not null || previous is not null) recording.EndSession();
            previous?.FlushDebugState();
        }
        finally
        {
            var hadSession = active is not null || previous is not null;
            active = null; session = null; activationReason = null;
            if (hadSession)
            {
                try { onSessionClosed?.Invoke(); }
                finally { resetAnalysis(); }
            }
        }
    }
}
