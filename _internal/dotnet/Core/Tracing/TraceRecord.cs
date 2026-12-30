using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

public abstract record TraceRecord;
public sealed record TracePreviousVolume(int Volume, string FileName);
public sealed record TraceHeader(string RecordingId, int Volume, TracePreviousVolume? PreviousVolume,
    string Language, string GeneratorVersion, string TimeZoneId, int TimeZoneOffsetMinutes,
    IReadOnlyDictionary<string, string> Resources, int Version = TraceJsonl.CurrentVersion) : TraceRecord;
public sealed record TraceEvent(long Sequence, long CapturedAtMs, string Type, EvidenceObject Data,
    EvidenceObject Source, long? ClientTickMs = null) : TraceRecord;
