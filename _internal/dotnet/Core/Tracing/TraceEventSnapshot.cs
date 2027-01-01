using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

/// <summary>Detach mutable producer evidence once; share internally owned immutable events between consumers.</summary>
public static class TraceEventSnapshot
{
    public static TraceEvent Capture(TraceEvent item) => (TraceEvent)item.Capture();
}
