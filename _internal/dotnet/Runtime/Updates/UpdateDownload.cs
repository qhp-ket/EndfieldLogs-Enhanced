using System.Net;
using System.Text.Json;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

namespace EndfieldLogs.Runtime.Updates;

public sealed record ReleaseAsset(string Name, long Size, string Digest, Uri Url);
public sealed record UpdateOption(ReleaseAsset Package, ReleaseAsset Metadata, bool Delta);
public sealed record DownloadStatus(string Phase, long Bytes = 0, long Total = 0);

public static class UpdateDownload
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = Timeout.InfiniteTimeSpan };
    private const string Metadata = ".update.json";

    internal static UpdateOption[] Options(JsonElement payload, string tag, string version, string current)
    {
        if (!payload.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return [];
        ReleaseAsset? Find(string name, long max)
        {
            var url = $"https://github.com/{ReleaseUpdates.Repository}/releases/download/{tag}/{name}";
            ReleaseAsset? found = null;
            foreach (var row in assets.EnumerateArray())
            {
                string Get(string key) => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var v)
                    && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                if (Get("name") != name) continue;
                var hash = Get("digest");
                if (found != null || Get("state") != "uploaded" || Get("browser_download_url") != url
                    || !row.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number
                    || !size.TryGetInt64(out var bytes) || bytes <= 0 || bytes > max
                    || !hash.StartsWith("sha256:", StringComparison.Ordinal) || hash.Length != 71 || !hash[7..].All(char.IsAsciiHexDigit))
                    return null;
                found = new(name, bytes, hash[7..].ToLowerInvariant(), new(url));
            }
            return found;
        }
        UpdateOption? Option(string? from)
        {
            string name = AssetName(version, from);
            return Find(name, MaxZip) is { } zip && Find(name + Metadata, 16384) is { } signed ? new(zip, signed, from != null) : null;
        }
        var full = Option(null);
        if (full == null) return [];
        var delta = Option(current);
        return delta != null && delta.Package.Size * 10 < full.Package.Size * 9 ? [delta, full] : [full];
    }

    internal static bool Allowed(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == "https" && uri.IsDefaultPort
        && uri.UserInfo == "" && uri.Host is "github.com" or "release-assets.githubusercontent.com" or
            "objects.githubusercontent.com" or "github-releases.githubusercontent.com";

    internal static async Task FetchAsync(ReleaseAsset asset, Stream output, Action<long> report,
        CancellationToken token, HttpClient? client = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        var uri = asset.Url;
        for (int redirect = 0; redirect <= 5; redirect++)
        {
            Require(Allowed(uri), "不受信任的下载来源");
            using HttpRequestMessage request = new(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("Endfield-Logs-Enhanced");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await (client ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Moved or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect && response.Headers.Location is { } location)
            {
                uri = new Uri(uri, location); continue;
            }
            response.EnsureSuccessStatusCode();
            Require(response.Content.Headers.ContentLength is not { } size || size == asset.Size, "下载长度不符");
            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new byte[81920];
            long received = 0;
            long last = 0;
            while (true)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var read = await input.ReadAsync(buffer, timeout.Token);
                if (read == 0) break;
                received += read;
                Require(received <= asset.Size, "下载文件超过声明大小");
                await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                if (Environment.TickCount64 - last >= 80 || received == asset.Size) { report(received); last = Environment.TickCount64; }
            }
            if (received != asset.Size) throw new IOException("下载未完成");
            return;
        }
        throw new IOException("下载重定向次数过多");
    }

    public static async Task<UpdateJob> PrepareAsync(string root, string current, ReleaseUpdate? update, string? local,
        IProgress<DownloadStatus> progress, CancellationToken token)
    {
        if (local != null) return await Attempt(null);
        if (update?.Options.FirstOrDefault() is not { } first) throw new InvalidDataException("没有可验证的更新包");
        try { return await Attempt(first); }
        catch (Exception error) when (first.Delta && !token.IsCancellationRequested &&
            error is DeltaMismatch or HttpRequestException or IOException or OperationCanceledException)
        {
            progress.Report(new("差量不可用，改用完整包…"));
            return await Attempt(update.Options.Last());
        }

        async Task<UpdateJob> Attempt(UpdateOption? option)
        {
            token.ThrowIfCancellationRequested();
            var job = UpdateJob.Create(root);
            try
            {
                progress.Report(new("验证发布签名…"));
                var installed = job.Current(current);
                byte[] metadata;
                if (option != null)
                {
                    using MemoryStream data = new();
                    await FetchAsync(option.Metadata, data, _ => { }, token);
                    metadata = data.ToArray();
                    Require(Hash(metadata) == option.Metadata.Digest, "发布信息校验失败");
                }
                else metadata = Read(local + Metadata, 16384);
                var info = PackageInfo.ReadSigned(metadata);
                UpdateJob.CheckBase(installed, info);
                if (option != null)
                    Require(info.Version == update!.Version && option.Package.Name == info.Zip.Path &&
                        info.Zip.Hash == option.Package.Digest && info.Zip.Size == option.Package.Size, "签名与发布资产不符");
                else Require(Path.GetFileName(local) == info.Zip.Path, "请选择原始文件名的官方 ZIP");
                if (option?.Delta == true)
                {
                    progress.Report(new("检查差量基础文件…"));
                    foreach (var item in installed.Files.Values)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!item.Matches(job.Installed(item.Path))) throw new DeltaMismatch("差量基础文件不匹配");
                    }
                }
                Save(job.At("release.json"), metadata);
                Space(root, info.Zip.Size);
                var path = job.At("package.zip");
                using (var output = File.Open(path, FileMode.CreateNew, FileAccess.Write))
                {
                    if (option != null)
                        await FetchAsync(option.Package, output, n => progress.Report(new(option.Delta ? "下载差量包" : "下载完整包", n, info.Zip.Size)), token);
                    else
                    {
                        using var input = File.OpenRead(local!);
                        Require(input.Length == info.Zip.Size, "本地 ZIP 大小不符");
                        await input.CopyToAsync(output, token);
                    }
                    output.Flush(true);
                }
                progress.Report(new("校验并准备安装文件…"));
                if (option?.Delta == true && !info.Zip.Matches(path)) throw new DeltaMismatch("差量下载损坏");
                job.Prepare(installed, info, token);
                token.ThrowIfCancellationRequested();
                return job;
            }
            catch { job.Clean(); throw; }
        }
    }
}
