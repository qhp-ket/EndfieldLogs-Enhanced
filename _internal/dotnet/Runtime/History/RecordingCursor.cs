using System.Security.Cryptography;
using System.Text;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Capture;

namespace EndfieldLogs.Runtime.History;

// One cursor per active writer. Only the summary accumulator and the running
// prefix digest survive a refresh. A reconnect needs the ordinary replay filter.
internal sealed class RecordingCursor : IDisposable
{
    private HistoryCatalog.SessionParser? parser;
    private SessionVolume? previous;
    private IncrementalHash? hash;
    private int line;

    internal IReadOnlyList<HistoryRecord> Read(RecordedBattle end, CancellationToken token)
    {
        var chain = SessionVolumes.Resolve(end.Path, token);
        var last = chain.Volumes[^1];
        if (!chain.IsComplete || !string.Equals(last.FilePath, Path.GetFullPath(end.Path), StringComparison.OrdinalIgnoreCase) || last.Signature.ByteSize < end.Bytes)
            throw new InvalidDataException("录制分卷已变化，请刷新记录");
        last = last with { Signature = last.Signature with { ByteSize = end.Bytes } };
        chain = chain with { Volumes = [.. chain.Volumes.SkipLast(1), last] };
        if (last.Header is null)
        {
            var lines = SessionVolumes.ReadLines(chain, token, allowAppend: true).Take(checked((int)end.EventCount));
            var raw = string.Join('\n', lines) + "\n";
            return new HistoryCatalog().ParseEvents(last.FilePath, raw, last.Signature, token)
                .Select(row => row with { SessionSource = chain }).ToArray();
        }
        if (end.Reconnected || chain.Volumes.Count != 1) return HistoryCatalog.ReadSession(chain, token);

        if (previous?.FilePath != last.FilePath || previous.Header != last.Header || previous.Signature.ByteSize > end.Bytes)
            Dispose();
        var offset = TimeSpan.FromMinutes(last.Header.TimeZoneOffsetMinutes);
        parser ??= new(last.FilePath, stamp => DateTimeOffset.FromUnixTimeMilliseconds(stamp).ToOffset(offset).DateTime);
        hash ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        string Digest() => Convert.ToHexStringLower(hash.GetCurrentHash());
        try
        {
            var rows = parser.Records;
            foreach (var raw in SessionVolumes.ReadFrom(chain, previous?.Signature.ByteSize ?? 0, token, true))
            {
                var count = rows.Count;
                parser.Observe(line, (EvidenceObject)EvidenceJson.Parse(raw));
                // A new squad/start closes the preceding record before this line.
                // A completion marker belongs to the battle it closes.
                if (rows.Count > count && rows[^1].SourceEndLine == line)
                    rows[^1] = rows[^1] with { SourcePrefixSha256 = Digest() };
                hash.AppendData(Encoding.UTF8.GetBytes(raw + "\n"));
                line++;
                if (rows.Count > count && rows[^1].SourceEndLine == line)
                    rows[^1] = rows[^1] with { SourcePrefixSha256 = Digest() };
            }
            if (line != end.EventCount) throw new InvalidDataException("录制事件行数不一致");
            previous = last;
            var result = rows.ToList();
            if (parser.Pending(line) is { } pending)
                result.Add(pending with { SourcePrefixSha256 = Digest() });
            return result.Select(row => row with { SessionSource = chain, SourceSignature = last.Signature }).ToArray();
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        hash?.Dispose();
        hash = null;
        parser = null;
        previous = null;
        line = 0;
    }
}
