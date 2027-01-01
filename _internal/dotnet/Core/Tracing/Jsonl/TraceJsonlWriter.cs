using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Tracing;

public sealed class TraceJsonlWriter : IDisposable
{
    private readonly StreamWriter writer;
    private readonly PythonSortedJson.Buffer buffer = new();
    private readonly TraceVolumeCodec codec;
    private readonly Action<EvidenceObject> emit;

    public TraceJsonlWriter(Stream destination, TraceHeader header, bool leaveOpen = false)
    {
        var line = TraceJsonl.Serialize(header);
        codec = TraceVolumeCodec.Create(header);
        writer = new(destination, TraceJsonl.Encoding, 16 * 1024, leaveOpen) { NewLine = "\n" };
        emit = WriteObject;
        try { writer.Write(line); }
        catch { writer.Dispose(); throw; }
    }

    public void Write(TraceEvent item) => codec.Write(item, emit);
    private void WriteObject(EvidenceObject value) => writer.WriteLine(buffer.Format(value, compact: true));
    public void Flush() => writer.Flush();
    public void Dispose() => writer.Dispose();
}
