using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

internal sealed class TraceV3Codec(TraceHeader header) : TraceNativeCodec(header)
{
    private readonly TraceV3Blocks blocks = new();
    private readonly TraceOperationClock clock = new();

    protected override void Define(EvidenceObject row) => blocks.Define(row);

    // The operation clock carries a session reference. Restore it before looking up the session ID.
    protected override EvidenceObject DecodeEvent(EvidenceObject row) =>
        blocks.Transform(ExpandSession(clock.Transform(row, writing: false)));
    protected override EvidenceObject EncodeEvent(EvidenceObject row, Action<EvidenceObject> emit) =>
        blocks.Transform(clock.Transform(row, writing: true), emit);
}
