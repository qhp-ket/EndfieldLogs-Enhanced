using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

public interface TraceRecord { }
public sealed record TracePreviousVolume(int Volume, string FileName);
public sealed record TraceHeader(string RecordingId, int Volume, TracePreviousVolume? PreviousVolume,
    string Language, string GeneratorVersion, string TimeZoneId, int TimeZoneOffsetMinutes,
    IReadOnlyDictionary<string, string> Resources, int Version = TraceJsonl.CurrentVersion) : TraceRecord;
public sealed record TraceEvent(long Sequence, long CapturedAtMs, string Type, EvidenceObject Data,
    EvidenceObject Source, long? ClientTickMs = null) : Events.BattleEvent(Sequence, CapturedAtMs, Type, Data, Source, ClientTickMs), TraceRecord
{
    internal override EvidenceObject ReadFields() => Data.Fields.ContainsKey("legacy_layout")
        ? TraceV1.NativeData(Data) : base.ReadFields();
}
