using System.Runtime.CompilerServices;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;

namespace EndfieldLogs.Runtime.Tracing;

/// <summary>
/// Only a complete pass can authorize skipping event bodies in a subsequent read.
/// Bind the index to the live volume chain and the digest of all original bytes.
/// Never trust an old catalog alone, and never retain decoded JSON graphs.
/// </summary>
internal sealed class TraceScan
{
    private sealed record Restart(int Volume, long VolumeFirst, long DecodeFrom, long Boundary);
    private sealed record Verified(byte[] Digest, List<Restart> Restarts, List<TraceJsonlReader.DefinitionIndex> Volumes);
    private static readonly ConditionalWeakTable<TraceVolumeChain, Verified> Checked = new();
    private readonly TraceVolumeChain chain;
    private readonly Verified? proof;
    private readonly Restart? start;
    private readonly List<Restart> restarts = [];
    private readonly List<TraceJsonlReader.DefinitionIndex> volumes = [];
    private bool finished, reconnected, official, officiallyClosed;
    private string? session;
    private long volumeFirst, clockSequence, clockTime;

    internal TraceScan(TraceVolumeChain chain, int before = 0)
    {
        this.chain = chain;
        if (Checked.TryGetValue(chain, out proof))
            start = proof.Restarts.FindLast(point => point.Boundary <= before);
    }

    internal int FirstVolume => start?.Volume ?? 0;
    internal long FirstSequence => start?.DecodeFrom ?? 1;
    internal int StartOrdinal => checked((int)((start?.Boundary ?? 1) - 1));
    internal bool SkipDecoding { get; private set; }
    internal IEnumerable<TraceEvent> Events(CancellationToken token) => TraceVolumes.ReadEvents(chain, this, token);

    internal TraceJsonlReader Open(int index, long sequence)
    {
        volumeFirst = sequence + 1;
        clockSequence = 0;
        return start != null && index == start.Volume
            ? proof!.Volumes[index].Resume(start.VolumeFirst, start.DecodeFrom)
            : new(indexDefinitions: proof == null && !reconnected);
    }

    internal void Observe(int volume, TraceEvent item)
    {
        if (proof != null || reconnected) return;
        if (item.Source.Get("session_id") is EvidenceText { Value.Length: > 0 } id)
        {
            session ??= id.Value;
            // Reconnect matching may suppress rows and restore cast identities.
            // In that case sequence numbers are not logical selection ordinals.
            if (session != id.Value)
            {
                reconnected = true;
                restarts.Clear();
                volumes.Clear();
                return;
            }
        }
        if (item.Type == "clock_tick")
        {
            clockSequence = item.Sequence;
            clockTime = item.CapturedAtMs;
        }
        if (item.Type is not ("official_timer" or "battle_timer")) return;
        var phase = (item.Data.Get("phase") as EvidenceText)?.Value;
        if (phase == "start")
        {
            if (item.Type == "official_timer") official = true;
            officiallyClosed = false;
            return;
        }
        // An ordinary timer end inside an official battle is not a context
        // boundary. Starts can inherit talents and energy, so never skip to one.
        var reset = item.Type == "battle_timer" && phase == "reset";
        if (!reset && (phase != "end" || (official || officiallyClosed) && item.Type != "official_timer")) return;
        official = false;
        officiallyClosed = item.Type == "official_timer";
        var first = clockSequence > 0 && clockTime == item.CapturedAtMs ? clockSequence : item.Sequence;
        restarts.Add(new(volume, volumeFirst, first, item.Sequence));
    }

    internal void EndVolume(TraceJsonlReader reader)
    {
        if (proof == null && !reconnected) volumes.Add(reader.FinishIndex());
    }

    internal void Drain(IEnumerator<TraceEvent> events, CancellationToken token)
    {
        SkipDecoding = proof != null;
        while (events.MoveNext()) token.ThrowIfCancellationRequested();
        if (!finished) throw new InvalidDataException("trace 读取中断，请刷新记录");
    }

    internal void Complete(byte[] digest)
    {
        var verified = proof ?? Checked.GetValue(chain, _ => new(digest, restarts, volumes));
        if (!verified.Digest.AsSpan().SequenceEqual(digest))
            throw new InvalidDataException("trace 内容已变化，请刷新记录");
        finished = true;
    }
}
