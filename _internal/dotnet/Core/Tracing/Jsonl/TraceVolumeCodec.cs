using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

/// <summary>One codec per file and direction. Definitions never advance the event sequence.</summary>
internal abstract class TraceVolumeCodec(TraceHeader header)
{
    private long? lastSequence = header.Volume == 1 ? 0 : null;

    internal static TraceVolumeCodec Create(TraceHeader header) => header.Version switch
    {
        1 => new TraceV1Codec(header),
        2 => new TraceV2Codec(header),
        3 => new TraceV3Codec(header),
        _ => throw new InvalidDataException("Unsupported trace version"),
    };

    internal void ResumeSequence(long firstSequence) => lastSequence = firstSequence - 1;

    internal TraceEvent? Read(EvidenceObject row)
    {
        if (Decode(row) is not { } value) return null;
        var item = (TraceEvent)TraceJsonl.Validate(value, header: false);
        Check(item);
        lastSequence = item.Sequence;
        return item;
    }

    internal void Write(TraceEvent item, Action<EvidenceObject> emit)
    {
        Check(item);
        var value = TraceJsonl.ValidatedObject(item);
        emit(Encode(value, item, emit));
        lastSequence = item.Sequence;
    }

    private void Check(TraceEvent item)
    {
        if (header.Version < 3 && item.Type is "buff_apply" or "buff_reduce")
            throw new InvalidDataException("BUFF applications and reductions require trace v3");
        if (lastSequence is long previous && (previous == long.MaxValue || item.Sequence != previous + 1))
            throw new InvalidDataException("Trace sequence is not continuous");
    }

    protected abstract EvidenceObject? Decode(EvidenceObject row);
    protected abstract EvidenceObject Encode(EvidenceObject row, TraceEvent item, Action<EvidenceObject> emit);
}
