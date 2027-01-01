using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Realtime;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.History;

/// <summary>
/// Forward-only checkpoint shared by cold selections in one request. The enumerator
/// retains volume definitions, operation clock and reconnect lookahead. The session
/// carries the same opening context as an isolated selection. Do not publish before Verify.
/// </summary>
internal sealed class StructuredSelection : IDisposable
{
    private readonly HistoryRecord original;
    private readonly TraceScan scan;
    private readonly IEnumerator<TraceEvent> events;
    private readonly CancellationToken token;
    private readonly LiveBattleSession prefix = new(() => throw new InvalidOperationException("Selection never calculates"),
        eventCalculatorFactory: () => throw new InvalidOperationException("Selection never calculates"));
    private int ordinal;
    private List<TraceEvent> previous = [];
    private int contextSize;

    internal StructuredSelection(HistoryRecord record, CancellationToken token)
    {
        var chain = record.StructuredSource!;
        if (!TraceVolumes.SameSources(chain, TraceVolumes.Resolve(record.FilePath, token)))
            throw new InvalidDataException("trace 分卷已变化，请刷新记录后重新加载");
        original = record;
        this.token = token;
        scan = new(chain, record.SourceStartLine);
        ordinal = scan.StartOrdinal;
        events = CaptureReplay.Events(scan.Events(token)).GetEnumerator();
    }

    internal SelectedHistoryEvents Next(HistoryRecord record)
    {
        var chain = original.StructuredSource!;
        if (record.StructuredSource is not { } source ||
            !ReferenceEquals(chain, source) && !TraceVolumes.SameSources(chain, source))
            throw new InvalidDataException("trace 分卷已变化，请刷新记录后重新加载");
        if (record.SourceStartLine < 0 || record.SourceEndLine <= record.SourceStartLine)
            throw new InvalidDataException("所选战斗没有有效的来源范围，请刷新记录");
        // Nonstandard overlapping ranges cannot resume from the end of the previous one.
        if (record.SourceStartLine < ordinal) return HistorySelection.Read(record, token: token);
        for (int i = contextSize; i < previous.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            prefix.FeedEvent(previous[i]);
        }
        while (ordinal < record.SourceStartLine) prefix.FeedEvent(Take());
        var selected = new List<TraceEvent>(prefix.HistoryEventContext());
        contextSize = selected.Count;
        while (ordinal < record.SourceEndLine) selected.Add(Take());
        // Delay feeding this range until there really is another cache miss.
        previous = selected;
        return new(selected, chain.Volumes[0].Header.TimeZoneOffsetMinutes);
    }

    private TraceEvent Take()
    {
        token.ThrowIfCancellationRequested();
        if (!events.MoveNext()) throw new InvalidDataException("trace 事件范围已变化，请刷新记录");
        ordinal++;
        return events.Current;
    }

    internal void Verify()
    {
        scan.Drain(events, token);
        if (!HistoryCatalog.SourcesUnchanged(original)) throw new InvalidDataException("trace 分卷已变化，请刷新记录");
    }

    public void Dispose() { events.Dispose(); prefix.Dispose(); }
}
