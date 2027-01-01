using System.Threading.Channels;

namespace EndfieldLogs.Runtime.Tracing;

// Single capture owner, single writer. A slow disk applies backpressure at a bounded
// number of business calls. A failed writer rejects all later writes in this file pair.
internal sealed class RecordingQueue
{
    private readonly Channel<Action> queue = Channel.CreateBounded<Action>(new BoundedChannelOptions(128)
    {
        SingleReader = true, FullMode = BoundedChannelFullMode.Wait
    });
    private readonly Task worker;

    internal RecordingQueue() => worker = Task.Run(Consume);
    internal bool Failed => worker.IsFaulted;

    private async Task Consume()
    {
        try
        {
            await foreach (var write in queue.Reader.ReadAllAsync().ConfigureAwait(false)) write();
        }
        finally { queue.Writer.TryComplete(); }
    }

    internal void Append(Action write)
    {
        if (queue.Writer.TryWrite(write)) return;
        try { queue.Writer.WriteAsync(write).AsTask().GetAwaiter().GetResult(); }
        catch (ChannelClosedException) { worker.GetAwaiter().GetResult(); throw; }
    }

    internal void Flush()
    {
        TaskCompletionSource fence = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Append(fence.SetResult);
        var completed = Task.WhenAny(worker, fence.Task).GetAwaiter().GetResult();
        completed.GetAwaiter().GetResult();
    }

    internal void Finish()
    {
        queue.Writer.TryComplete();
        worker.GetAwaiter().GetResult();
    }
}
