using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

/// <summary>Incremental UTF-8 framing. A partial active-file tail remains pending.</summary>
public sealed class TraceJsonlReader : IDisposable
{
    private readonly MemoryStream pending = new();
    private readonly EvidenceJson.ReadOnlyContext context = new();
    private TraceVolumeCodec? codec;
    // Definitions do not consume sequence numbers. Remember only their physical
    // line numbers, not the decoded rows or the reference tables of old volumes.
    private readonly List<long>? definitions;
    private readonly long[]? replayDefinitions;
    private int definition;
    private long lineNumber, skip, firstSequence;

    public TraceJsonlReader() { }

    public TraceJsonlReader(bool indexDefinitions)
    {
        if (indexDefinitions) definitions = [];
    }

    private TraceJsonlReader(long[] lines, long skip, long firstSequence)
    {
        replayDefinitions = lines;
        this.skip = skip;
        this.firstSequence = firstSequence;
    }

    public sealed class DefinitionIndex
    {
        private readonly long[] lines;
        internal DefinitionIndex(long[] lines) => this.lines = lines;

        // For a scan of the SAME validated bytes only. The caller still checks
        // the digest and all volume boundaries before exposing selected rows.
        public TraceJsonlReader Resume(long volumeFirst, long from)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(volumeFirst, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(from, volumeFirst);
            return new(lines, from - volumeFirst, from);
        }
    }

    public DefinitionIndex FinishIndex() =>
        definitions != null && Header != null && pending.Length == 0 ? new([.. definitions])
        : throw new InvalidOperationException("A complete indexed trace volume is required");

    public TraceHeader? Header { get; private set; }
    public long PendingBytes => pending.Length;

    public IReadOnlyList<TraceRecord> Feed(ReadOnlySpan<byte> bytes)
    {
        List<TraceRecord> records = [];
        while (!bytes.IsEmpty)
        {
            var newline = bytes.IndexOf((byte)'\n');
            if (newline < 0) { pending.Write(bytes); break; }
            var line = bytes[..newline];
            if (pending.Length != 0)
            {
                pending.Write(line);
                line = pending.GetBuffer().AsSpan(0, checked((int)pending.Length));
            }
            lineNumber++;
            if (codec is null)
            {
                Header = (TraceHeader)TraceJsonl.Validate(TraceJsonl.ReadObject(line, context), header: true);
                codec = TraceVolumeCodec.Create(Header);
                if (firstSequence > 0) codec.ResumeSequence(firstSequence);
                records.Add(Header);
            }
            else if (skip > 0)
            {
                if (definition < replayDefinitions!.Length && lineNumber == replayDefinitions[definition])
                {
                    if (codec.Read(TraceJsonl.ReadObject(line, context)) != null)
                        throw new InvalidDataException("Expected an indexed trace definition");
                    definition++;
                }
                else skip--;
            }
            else if (codec.Read(TraceJsonl.ReadObject(line, context)) is { } item) records.Add(item);
            else definitions?.Add(lineNumber);

            if (pending.Length != 0) pending.SetLength(0);
            bytes = bytes[(newline + 1)..];
        }
        return records;
    }

    public void Dispose() { pending.Dispose(); context.Clear(); }
}
