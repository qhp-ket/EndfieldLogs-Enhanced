using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

namespace EndfieldLogs.Runtime.Updates;

public sealed record ReleaseAsset(string Name, long Size, string Digest, Uri Url);
public sealed record UpdateOption(ReleaseAsset Package, ReleaseAsset Metadata, bool Delta);
public sealed record DownloadStatus(string Phase, long Bytes = 0, long Total = 0);

public static partial class UpdateDownload
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = Timeout.InfiniteTimeSpan };
    public static IReadOnlyList<string> Mirrors { get; } = Array.AsReadOnly<string>(["gh-proxy.org", "ghproxy.vip"]);
    public const string Automatic = "auto";
    public static string NormalizeMirror(string value) =>
        value == Automatic || Mirrors.Contains(value, StringComparer.Ordinal) ? value : "";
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
        CancellationToken token, HttpClient? client = null, string mirror = "", Action? fallback = null, Action<string>? selected = null)
    {
        // Always validate the canonical release URL before applying a mirror prefix.
        Require(Allowed(asset.Url), "不受信任的下载来源");
        var host = NormalizeMirror(mirror);
        if (host.Length > 0)
        {
            Require(asset.Url.AbsoluteUri.StartsWith($"https://github.com/{ReleaseUpdates.Repository}/releases/download/",
                StringComparison.Ordinal), "镜像仅支持本项目的发布附件");
            if (host == Automatic)
            {
                await FetchAutomaticAsync(asset, output, report, token, client, selected);
                return;
            }
            try
            {
                await TransferAsync(asset, new($"https://{host}/{asset.Url.AbsoluteUri}"), output, report, token, client, true);
                return;
            }
            catch (Exception error) when (!token.IsCancellationRequested &&
                error is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or UriFormatException)
            {
                // A failed mirror must not leave a partial ZIP in front of the official copy.
                output.SetLength(0);
                output.Position = 0;
                fallback?.Invoke();
            }
        }
        await TransferAsync(asset, asset.Url, output, report, token, client, false);
    }

    private static async Task TransferAsync(ReleaseAsset asset, Uri uri, Stream output, Action<long> report,
        CancellationToken token, HttpClient? client, bool mirrored, Func<bool>? claim = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        using var digest = mirrored || claim != null ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        for (int redirect = 0; redirect <= 5; redirect++)
        {
            // Only the initial request may use the selected mirror. Redirects stay on GitHub.
            Require((mirrored && redirect == 0) || Allowed(uri), "不受信任的下载来源");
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
            var buffer = new byte[claim == null ? 81920 : 128 * 1024];
            long received = 0;
            if (claim != null)
            {
                // Probe on the actual response, then keep streaming from the winning connection.
                var count = (int)Math.Min(asset.Size, buffer.Length);
                await input.ReadExactlyAsync(buffer.AsMemory(0, count), timeout.Token);
                if (count == asset.Size)
                    Require(Convert.ToHexStringLower(SHA256.HashData(buffer.AsSpan(0, count))) == asset.Digest,
                        "下载摘要不符");
                else
                    Require(buffer.AsSpan(0, 4).SequenceEqual("PK\u0003\u0004"u8), "更新包格式不符");
                if (!claim()) return;
                await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                if (count == asset.Size) { report(count); return; }
                digest!.AppendData(buffer, 0, count);
                received = count;
                report(received);
            }
            long last = 0;
            while (true)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var read = await input.ReadAsync(buffer, timeout.Token);
                if (read == 0) break;
                received += read;
                Require(received <= asset.Size, "下载文件超过声明大小");
                digest?.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                if (Environment.TickCount64 - last >= 80 || received == asset.Size) { report(received); last = Environment.TickCount64; }
            }
            if (received != asset.Size) throw new IOException("下载未完成");
            if (digest != null) Require(Convert.ToHexStringLower(digest.GetHashAndReset()) == asset.Digest, "下载文件校验失败");
            return;
        }
        throw new IOException("下载重定向次数过多");
    }

    public static async Task<UpdateJob> PrepareAsync(string root, string current, ReleaseUpdate? update, string? local,
        IProgress<DownloadStatus> progress, CancellationToken token, string mirror = "")
    {
        void Fallback() => progress.Report(new("镜像不可用，正在从 GitHub 重试…"));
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
                    await FetchAsync(option.Metadata, data, _ => { }, token, mirror: mirror, fallback: Fallback);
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
                    {
                        var phase = option.Delta ? "下载差量包" : "下载完整包";
                        if (mirror == Automatic) progress.Report(new("正在检测下载源…"));
                        await FetchAsync(option.Package, output, n => progress.Report(new(phase, n, info.Zip.Size)),
                            token, mirror: mirror, fallback: Fallback, selected: name =>
                                phase = (option.Delta ? "下载差量包" : "下载完整包") + " · " + name);
                    }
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
