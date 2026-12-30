using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

/// <summary>Incremental UTF-8 framing. A partial active-file tail remains pending.</summary>
public sealed class TraceJsonlReader : IDisposable
{
    private readonly MemoryStream pending = new();
    private readonly EvidenceJson.ReadOnlyContext context = new();
    private TraceVolumeCodec? codec;
    public TraceHeader? Header { get; private set; }
    public long PendingBytes => pending.Length;

    public IReadOnlyList<TraceRecord> Feed(ReadOnlySpan<byte> bytes)
    {
        List<TraceRecord> records = [];
        while (!bytes.IsEmpty)
        {
            var newline = bytes.IndexOf((byte)'\n');
            var length = newline < 0 ? bytes.Length : newline;
            pending.Write(bytes[..length]);
            if (newline < 0) break;
            var line = TraceJsonl.Encoding.GetString(pending.GetBuffer(), 0, checked((int)pending.Length));
            var value = TraceJsonl.ReadObject(line, context);
            if (codec is null)
            {
                Header = (TraceHeader)TraceJsonl.Validate(value, header: true);
                codec = TraceVolumeCodec.Create(Header);
                records.Add(Header);
            }
            else if (codec.Read(value) is { } item) records.Add(item);

            pending.SetLength(0);
            bytes = bytes[(newline + 1)..];
        }
        return records;
    }

    public void Dispose() { pending.Dispose(); context.Clear(); }
}
