using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

/// <summary>V1 stores the entire event inline. TraceV1 projects its layout at the consumer boundary.</summary>
internal sealed class TraceV1Codec(TraceHeader header) : TraceVolumeCodec(header)
{
    protected override EvidenceObject Decode(EvidenceObject row) => row;
    protected override EvidenceObject Encode(EvidenceObject row, TraceEvent item, Action<EvidenceObject> emit) => row;
}
