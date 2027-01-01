using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Models;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Events;

namespace EndfieldLogs.Runtime.Tracing;

/// <summary>Adapts business observations to legacy lines or versioned trace events for replay and export.</summary>
public sealed class TraceBridge
{
    private readonly BattleEventBuilder builder;

    public TraceBridge(Action<string> lineSink, SkillResourceCatalog? identities = null,
        TimeZoneInfo? timeZone = null, Func<long>? clock = null, Action<TraceEvent>? damageSink = null,
        Action<TraceEvent>? eventSink = null, int traceVersion = TraceJsonl.CurrentVersion)
    {
        if (damageSink != null && eventSink != null)
            throw new ArgumentException("Choose one structured event destination");
        builder = new(eventSink == null ? null : item => eventSink(TraceModel.Encode(item)),
            identities, eventSink != null && traceVersion >= 3, lineSink, timeZone, clock,
            damageSink == null ? null : item => damageSink(TraceModel.Encode(item)));
    }

    internal Action<System.Numerics.BigInteger, string>? SkillStarted { set => builder.SkillStarted = value; }
    internal Action<BuffChange>? BuffChanged { set => builder.BuffChanged = value; }
    public void Handle(BattleLogEvent value) => builder.Handle(value);
    public void Handle(EvidenceObject source) => builder.Handle(source);
    public void BeginCaptureSession(long? timestampMs = null) => builder.BeginCaptureSession(timestampMs);
    public void EndCaptureSession(long? timestampMs = null) => builder.EndCaptureSession(timestampMs);
    public void FlushPending() => builder.FlushPending();
}
