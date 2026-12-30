using System.Security.Cryptography;
using System.Text;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Realtime;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.History;

public sealed record SelectedHistoryEvents(IReadOnlyList<TraceEvent> Events, int Offset)
{
    // Time-only replay unfolds midnight relative to its first event, not first hit.
    public DateOnly ReferenceDate => Events.Count > 0
        ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(Events[0].CapturedAtMs).ToOffset(TimeSpan.FromMinutes(Offset)).DateTime)
        : throw new InvalidDataException("所选记录没有可供分析的事件");
}

/// <summary>One indexed battle and its original prefix context. Never carries earlier damage.</summary>
public static class HistorySelection
{
    public static SelectedHistoryEvents Read(HistoryRecord record, SkillResourceCatalog? identities = null,
        TimeZoneInfo? timeZone = null, CancellationToken token = default)
    {
        if (record.SourceStartLine < 0 || record.SourceEndLine <= record.SourceStartLine)
            throw new InvalidDataException("所选战斗没有有效的来源范围，请刷新记录");
        using LiveBattleSession prefix = new(() => throw new InvalidOperationException("Selection never calculates"),
            eventCalculatorFactory: () => throw new InvalidOperationException("Selection never calculates"));
        List<TraceEvent> selected = []; var ordinal = 0;
        void Accept(TraceEvent item) { if (ordinal < record.SourceStartLine) prefix.FeedEvent(item); else selected.Add(item); }
        if (record.StructuredSource is not null)
        {
            var chain = TraceVolumes.Resolve(record.FilePath, token);
            if (!TraceVolumes.SameSources(record.StructuredSource, chain)) throw new InvalidDataException("trace 分卷已变化，请刷新记录后重新加载");
            foreach (var item in CaptureReplay.Events(TraceVolumes.ReadEvents(chain, token)))
            {
                if (ordinal == record.SourceStartLine) selected.AddRange(prefix.HistoryEventContext());
                if (ordinal < record.SourceEndLine) Accept(item);
                ordinal++;
            }
            if (ordinal < record.SourceEndLine || !HistoryCatalog.SourcesUnchanged(record)) throw new InvalidDataException("trace 事件范围已变化，请刷新记录");
            return new(selected, chain.Volumes[0].Header.TimeZoneOffsetMinutes);
        }
        var session = SessionVolumes.Resolve(record.FilePath, token);
        if (record.SessionSource is { } original && !SessionVolumes.RetainsSources(original, session))
            throw new InvalidDataException("原始 session 分卷已变化或不完整，请刷新记录后重新加载");
        if (record.SourcePrefixSha256.Length == 0 && !HistoryCatalog.SourcesUnchanged(record))
            throw new InvalidDataException("session 分卷已变化，请刷新记录");
        var offset = session.Volumes[0].Header?.TimeZoneOffsetMinutes
            ?? (int)(timeZone ?? TimeZoneInfo.Local).GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(record.StartedAtMs)).TotalMinutes;
        var zone = TimeZoneInfo.CreateCustomTimeZone("session-selection", TimeSpan.FromMinutes(offset), "session-selection", "session-selection");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        TraceBridge bridge = new(_ => throw new InvalidOperationException("Selection emitted legacy text"), identities, zone, eventSink: Accept);
        var consumed = 0;
        IEnumerable<string> VerifiedLines()
        {
            // Every original line participates in the integrity check, including replays.
            foreach (var raw in SessionVolumes.ReadLines(session, token, allowAppend: record.SourcePrefixSha256.Length > 0).Take(record.SourceEndLine))
            {
                hash.AppendData(Encoding.UTF8.GetBytes(raw.TrimEnd('\r') + "\n"));
                consumed++;
                yield return raw;
            }
        }
        foreach (var (line, row) in CaptureReplay.SessionRows(VerifiedLines(), token))
        {
            ordinal = line;
            if (ordinal == record.SourceStartLine) selected.AddRange(prefix.HistoryEventContext());
            bridge.Handle(row);
        }
        bridge.EndCaptureSession();
        if (consumed != record.SourceEndLine || record.SourcePrefixSha256.Length > 0
            && Convert.ToHexStringLower(hash.GetCurrentHash()) != record.SourcePrefixSha256)
            throw new InvalidDataException("所选战斗的原始 session 内容已变化，请刷新记录后重新加载");
        return new(selected, offset);
    }
}
