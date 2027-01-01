namespace EndfieldLogs.Runtime.Updates;

public static partial class UpdateDownload
{
    // Each contender buffers only its own prefix. Only the winner ever writes to the destination.
    private static async Task FetchAutomaticAsync(ReleaseAsset asset, Stream output, Action<long> report,
        CancellationToken token, HttpClient? client, Action<string>? selected)
    {
        List<string> hosts = ["", .. Mirrors];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var sources = hosts.Select(_ => CancellationTokenSource.CreateLinkedTokenSource(token)).ToArray();
            int winner = -1;
            bool Claim(int index)
            {
                if (Interlocked.CompareExchange(ref winner, index, -1) != -1) return false;
                for (var i = 0; i < sources.Length; i++)
                    if (i != index) sources[i].Cancel();
                selected?.Invoke(hosts[index].Length == 0 ? "GitHub 官方" : hosts[index]);
                return true;
            }

            async Task<Exception?> TryAsync(int index)
            {
                var host = hosts[index];
                var uri = host.Length == 0 ? asset.Url : new Uri($"https://{host}/{asset.Url.AbsoluteUri}");
                try
                {
                    await TransferAsync(asset, uri, output, report, sources[index].Token, client,
                        host.Length > 0, () => Claim(index)).ConfigureAwait(false);
                    return null;
                }
                catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException
                    or OperationCanceledException or UriFormatException) { return e; }
            }

            Exception?[] errors;
            try { errors = await Task.WhenAll(Enumerable.Range(0, hosts.Count).Select(TryAsync)).ConfigureAwait(false); }
            finally { foreach (var source in sources) source.Dispose(); }
            token.ThrowIfCancellationRequested();
            if (winner < 0) throw new IOException("没有可用的下载源", errors[0]);
            if (errors[winner] == null) return;
            if (hosts.Count == 1) throw new IOException("更新文件下载失败", errors[winner]);
            hosts.RemoveAt(winner);
            output.SetLength(0);
            output.Position = 0;
        }
    }
}
