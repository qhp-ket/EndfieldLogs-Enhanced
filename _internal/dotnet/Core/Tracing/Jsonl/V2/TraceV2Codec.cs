using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

internal sealed class TraceV2Codec(TraceHeader header) : TraceNativeCodec(header)
{
    private readonly TraceReferences references = new();

    protected override void Define(EvidenceObject row) => references.Define(row);
    protected override EvidenceObject DecodeEvent(EvidenceObject row) =>
        (EvidenceObject)references.Decode(ExpandSession(row));
    protected override EvidenceObject EncodeEvent(EvidenceObject row, Action<EvidenceObject> emit) =>
        (EvidenceObject)references.Encode(row, emit);
}
