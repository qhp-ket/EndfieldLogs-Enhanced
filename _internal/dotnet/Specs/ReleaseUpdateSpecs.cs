using System.Net;
using System.Text;
using System.Text.Json;
using EndfieldLogs.Runtime.Updates;

internal static class ReleaseUpdateSpecs
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token); }
    private sealed class UnboundedContent(int size) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(new byte[size]).AsTask();
    }
    public static void Run(Action<bool, string> check)
    {
        ReleaseUpdate? Parse(string tag, string current, string ignored = "", string extra = "")
        { using var json = JsonDocument.Parse($$"""{"tag_name":"{{tag}}","published_at":"2026-10-28T10:20:30Z"{{extra}}} """); return ReleaseUpdates.Parse(json.RootElement, current, ignored); }
        var release = Parse("v0.2.1", "0.2.0")!;
        check(release.Version == "0.2.1" && release.Url.AbsoluteUri == "https://github.com/qhp-ket/EndfieldLogs-Enhanced/releases/tag/v0.2.1" && release.PublishedAt.Offset == TimeSpan.Zero, "Official stable metadata yields version, timezone and constructed URL");
        check(Parse("v0.2.1", "0.2.1") is null && Parse("v0.2.0", "0.2.1") is null && Parse("v0.2.1", "0.2.1-dev.2") is not null, "Equal or older stable release is suppressed; same-version development build may upgrade");
        check(Parse("v0.2.1", "0.2.0", "v0.2.1") is null && Parse("v0.2.1", "0.2.0", extra: ",\"prerelease\":true") is null && Parse("v0.2.1", "0.2.0", extra: ",\"draft\":true") is null, "Ignored, draft and prerelease candidates do not notify");
        check(new[] { "v01.2.3", "0.2.1-beta", "0.2.1+build", "../../evil", "https://evil.example" }.All(tag => Parse(tag, "0.0.0") is null), "Stable tags reject leading zeros, suffixes and URL injection");
        check(Parse("v999999999999999999999999.1.0", "999999999999999999999998.9.9") is not null, "Version comparison is numerical without integer overflow");
        using (var naive = JsonDocument.Parse("""{"tag_name":"v1.0.0","published_at":"2026-10-28T10:20:30"}""")) check(ReleaseUpdates.Parse(naive.RootElement, "0.0.0") is null, "Timezone-less publication is rejected");
        string Asset(string name, int bytes) => JsonSerializer.Serialize(new { name, size = bytes, state = "uploaded",
            digest = "sha256:" + new string('a', 64), browser_download_url = $"https://github.com/{ReleaseUpdates.Repository}/releases/download/v0.3.2/{name}" });
        UpdateOption[] Select(params string[] assets) => Parse("v0.3.2", "0.3.1", extra: ",\"assets\":[" + string.Join(',', assets) + "]")!.Options;
        string full = UpdateFiles.AssetName("0.3.2"), delta = UpdateFiles.AssetName("0.3.2", "0.3.1");
        string Meta(string name) => Asset(name + ".update.json", 530);
        check(Select(Asset(full, 10000), Meta(full), Asset(delta, 200), Meta(delta), Asset("uploader.zip", 1),
            Asset("python-windows-x64.zip", 2)).Select(o => o.Delta).SequenceEqual(new[] { true, false }), "Only matching native assets; prefer one direct delta");
        check(Select(Asset(full, 10000), Meta(full), Asset(delta, 9800), Meta(delta)).Single().Delta == false, "Avoid marginal deltas");
        check(Select(Asset(full, 10000)).Length == 0 && Select(Asset(full, 10000).Replace("github.com", "example.org"), Meta(full)).Length == 0 &&
            Select(Asset(full, 10000), Asset(full, 10000), Meta(full)).Length == 0, "Reject missing, duplicate and untrusted assets");
        check(UpdateDownload.Allowed(new("https://release-assets.githubusercontent.com/test")) &&
            !UpdateDownload.Allowed(new("https://github.com.evil.example/")) && !UpdateDownload.Allowed(new("http://github.com/")) &&
            !UpdateDownload.Allowed(new("https://github.com:8443/test")), "Restrict redirects to official HTTPS endpoints");
        var canonical = Select(Asset(full, 3), Meta(full)).Single().Package with { Digest = UpdateFiles.Hash(new byte[] { 1, 2, 3 }) };
        foreach (var host in UpdateDownload.Mirrors)
        {
            List<Uri> requests = [];
            var damaged = false;
            using HttpClient client = new(new Handler((request, _) =>
            {
                requests.Add(request.RequestUri!);
                byte[] bytes = damaged && request.RequestUri!.Host == host ? [9, 9, 9] : [1, 2, 3];
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
            }));
            using MemoryStream result = new();
            UpdateDownload.FetchAsync(canonical, result, _ => { }, default, client, host).GetAwaiter().GetResult();
            check(requests.Count == 1 && requests[0].AbsoluteUri == $"https://{host}/{canonical.Url.AbsoluteUri}",
                "Use only the selected mirror for a signed release asset");
            requests.Clear();
            damaged = true;
            result.SetLength(0);
            UpdateDownload.FetchAsync(canonical, result, _ => { }, default, client, host).GetAwaiter().GetResult();
            check(requests.Count == 2 && requests[1] == canonical.Url && result.Length == 3 &&
                UpdateFiles.Hash(result.ToArray()) == canonical.Digest, "Discard corrupted mirror bytes before official retry");
        }
        check(UpdateDownload.NormalizeMirror("unlisted.example") == "", "Unknown mirror settings default to GitHub");
        var latest = $$"""
            {"tag_name":"v0.3.2","published_at":"2026-10-28T10:20:30Z","assets":[{{Asset(full, 10000)}},{{Meta(full)}}]}
            """;
        foreach (var host in UpdateDownload.Mirrors)
        {
            List<Uri> requests = [];
            using HttpClient client = new(new Handler((request, _) =>
            {
                requests.Add(request.RequestUri!);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(latest) });
            }));
            var mirrored = ReleaseUpdates.CheckAsync("0.3.1", client: client, mirror: host).GetAwaiter().GetResult();
            check(requests.Single().AbsoluteUri == $"https://{host}/{ReleaseUpdates.Endpoint.AbsoluteUri}" &&
                mirrored?.Options.Single().Package.Url.Host == "github.com", "Mirror checks retain canonical package URLs");
            requests.Clear();
            check(ReleaseUpdates.CheckAsync("0.3.2", client: client, mirror: host).GetAwaiter().GetResult() is null &&
                requests.Single().Host == host, "Valid current mirror version needs no official request");
        }
        foreach (var (code, body) in new[] { (403, "{}"), (404, "{}"), (200, "<html>"), (200, "{}") })
        {
            List<Uri> requests = [];
            using HttpClient client = new(new Handler((request, _) =>
            {
                requests.Add(request.RequestUri!);
                return Task.FromResult(request.RequestUri == ReleaseUpdates.Endpoint
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(latest) }
                    : new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(body) });
            }));
            var host = UpdateDownload.Mirrors[0];
            var retried = ReleaseUpdates.CheckAsync("0.3.1", client: client, mirror: host).GetAwaiter().GetResult();
            check(retried?.Version == "0.3.2" && requests.Count == 2 && requests[0].Host == host &&
                requests[1] == ReleaseUpdates.Endpoint, "Failed mirror lookup retries GitHub exactly once");
        }
        using (CancellationTokenSource cancel = new())
        {
            int attempts = 0;
            using HttpClient client = new(new Handler((_, token) =>
            {
                attempts++;
                cancel.Cancel();
                return Task.FromCanceled<HttpResponseMessage>(token);
            }));
            var stopped = false;
            try { ReleaseUpdates.CheckAsync("0.3.1", token: cancel.Token, client: client,
                mirror: UpdateDownload.Mirrors[0]).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { stopped = true; }
            check(stopped && attempts == 1, "Cancelled mirror check does not retry");
        }
        CheckAutomaticSelection(check, canonical, latest);
        foreach (string unsafeName in new[] { "../escape", "abc/..", "C:/windows", "/root", @"a\b", "foo:stream", "a/LPT1.dat", "NUL", "X./a", ".DEV-GUI/test" })
        {
            var rejected = false;
            try { UpdateFiles.ValidatePath(unsafeName); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "Reject update member " + unsafeName);
        }
        using (HttpClient redirect = new(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
            { Headers = { Location = new Uri("https://example.org/untrusted") } }))))
        {
            bool rejected = false;
            try { UpdateDownload.FetchAsync(new(full, 20, "", new("https://github.com/test")), Stream.Null, _ => { }, default, redirect).GetAwaiter().GetResult(); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, "Stop before following a non-GitHub redirect");
        }
        using (HttpClient invalidSize = new(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new UnboundedContent(21) }))))
        {
            bool rejected = false;
            try { UpdateDownload.FetchAsync(new(full, 20, "", new("https://github.com/test")), Stream.Null, _ => { }, default, invalidSize).GetAwaiter().GetResult(); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, "Download cannot grow past signed size");
        }
        using (HttpClient download = new(new Handler((request, _) => Task.FromResult(request.RequestUri!.Host == "github.com"
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://release-assets.githubusercontent.com/demo") } }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[100000]) }))))
        {
            ReleaseAsset asset = new(full, 100000, "", new("https://github.com/test"));
            using MemoryStream result = new();
            long completed = 0;
            UpdateDownload.FetchAsync(asset, result, n => completed = n, default, download).GetAwaiter().GetResult();
            check(completed == asset.Size && result.Length == asset.Size, "CDN redirect and final byte progress");
            using CancellationTokenSource cancel = new();
            bool cancelled = false;
            try { UpdateDownload.FetchAsync(asset, Stream.Null, _ => cancel.Cancel(), cancel.Token, download).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { cancelled = true; }
            check(cancelled, "Cancellation stops a transfer");
        }
        bool space = false, downgrade = false;
        try { UpdateFiles.Space(Path.GetTempPath(), 1L << 60); } catch (IOException) { space = true; }
        try { UpdateJob.CheckBase(new("0.3.2", new(), ""), new("0.3.1", null, null, "", new(full, 20, ""))); }
        catch (InvalidDataException) { downgrade = true; }
        check(space && downgrade, "Reject insufficient space and lower versions before installation");
        check(Parse("v0.3.2", "0.3.2-alpha")?.Version == "0.3.2" &&
            Parse("v0.3.2-alpha", "0.3.1") is null && Parse("v0.3.1", "0.3.2-alpha") is null,
            "An alpha installation discovers the corresponding stable release only");
        bool CanUpgrade(string from, string to)
        {
            try
            {
                UpdateJob.CheckBase(new(from, new(), ""), new(to, null, null, "", new(full, 20, "")));
                return true;
            }
            catch (InvalidDataException) { return false; }
        }
        check(CanUpgrade("0.3.1", "0.3.2-alpha") && CanUpgrade("0.3.2-alpha", "0.3.2")
            && !CanUpgrade("0.3.2", "0.3.2-alpha") && !CanUpgrade("0.3.2-alpha", "0.3.2-alpha"),
            "Signed package version ordering includes the alpha to stable transition");
        check(new[] { "0.3.2.0", "v0.3.2", "00.3.2", "0.3.2-alpha-alpha", "0.3.2-alpha/.." }
            .All(value => !CanUpgrade("0.3.1", value)), "Reject noncanonical package versions");
        var requested = false;
        using (HttpClient client = new(new Handler((request, _) =>
        {
            requested = request.RequestUri == ReleaseUpdates.Endpoint && request.Headers.UserAgent.ToString() == "Endfield-Logs-Enhanced" && request.Headers.Accept.ToString().Contains("application/vnd.github+json", StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"tag_name":"v1.0.0","published_at":"2026-10-28T10:20:30Z","html_url":"https://evil.example"}""", Encoding.UTF8, "application/json") });
        })))
        {
            var result = ReleaseUpdates.CheckAsync("0.0.0", client: client).GetAwaiter().GetResult();
            check(requested && result?.Url.Host == "github.com", "HTTP fetch uses fixed endpoint and required headers; payload URL never controls navigation");
        }
        using (HttpClient missing = new(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)))))
            check(ReleaseUpdates.CheckAsync("0.0.0", client: missing).GetAwaiter().GetResult() is null, "No published release is a normal no-update result");
        using (HttpClient large = new(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnboundedContent(1024 * 1024 + 1) }))))
        {
            var rejected = false; try { ReleaseUpdates.CheckAsync("0.0.0", client: large).GetAwaiter().GetResult(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "Chunked or unknown-size response is bounded to one MiB");
        }
        using (HttpClient stalled = new(new Handler(async (_, token) => { await Task.Delay(Timeout.Infinite, token); return new(HttpStatusCode.OK); })))
        using (CancellationTokenSource cancel = new())
        {
            var pending = ReleaseUpdates.CheckAsync("0.0.0", token: cancel.Token, client: stalled); cancel.Cancel();
            var stopped = false; try { pending.GetAwaiter().GetResult(); } catch (OperationCanceledException) { stopped = true; }
            check(stopped, "Closing cancels an in-flight HTTP request");
        }
    }

    private static void CheckAutomaticSelection(Action<bool,string> check, ReleaseAsset small, string latest)
    {
        const string auto = UpdateDownload.Automatic;
        List<string> attempts = [];
        using (HttpClient api = new(new Handler((request, _) =>
        {
            attempts.Add(request.RequestUri!.Host);
            return Task.FromResult(attempts.Count == 1 ? new HttpResponseMessage(HttpStatusCode.Forbidden) :
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(latest) });
        })))
        {
            var result = ReleaseUpdates.CheckAsync("0.3.1", client: api, mirror: auto).GetAwaiter().GetResult();
            check(result?.Version == "0.3.2" && attempts.SequenceEqual(["api.github.com", UpdateDownload.Mirrors[0]]),
                "Automatic version lookup prefers the official API then retries a mirror");
        }

        static HttpResponseMessage Ok(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        using MemoryStream data = new();
        string? winner = null;
        var slowCancelled = false;
        using (HttpClient client = new(new Handler(async (request, token) =>
        {
            if (request.RequestUri!.Host == "github.com")
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { slowCancelled = token.IsCancellationRequested; }
            }
            return Ok(request.RequestUri!.Host == UpdateDownload.Mirrors[0] ? [9, 9, 9] : [1, 2, 3]);
        })))
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(3));
            UpdateDownload.FetchAsync(small, data, _ => { }, limit.Token, client, auto,
                selected: host => winner = host).GetAwaiter().GetResult();
            check(slowCancelled && winner == UpdateDownload.Mirrors[1] && UpdateFiles.Hash(data.ToArray()) == small.Digest,
                "Automatic downloads skip damaged small files and cancel slower connections");
        }

        byte[] bytes = new byte[180_000];
        "PK\u0003\u0004"u8.CopyTo(bytes);
        var package = small with { Size = bytes.Length, Digest = UpdateFiles.Hash(bytes) };
        var corrupt = bytes.ToArray();
        corrupt[^1] = 42;
        List<string> winners = [];
        using (HttpClient client = new(new Handler((request, _) =>
            Task.FromResult(Ok(request.RequestUri!.Host == "github.com" ? corrupt : bytes)))))
        {
            data.SetLength(0);
            UpdateDownload.FetchAsync(package, data, _ => { }, default, client, auto,
                selected: winners.Add).GetAwaiter().GetResult();
            check(winners.SequenceEqual(["GitHub 官方", UpdateDownload.Mirrors[0]]) && data.ToArray().SequenceEqual(bytes),
                "Invalid digest after the initial prefix discards all bytes and retries another source");
        }

        using (HttpClient client = new(new Handler((_, _) => Task.FromResult(Ok(new byte[bytes.Length])))))
        {
            data.SetLength(0);
            bool rejected = false;
            try { UpdateDownload.FetchAsync(package, data, _ => { }, default, client, auto).GetAwaiter().GetResult(); }
            catch (IOException) { rejected = true; }
            check(rejected && data.Length == 0, "Invalid ZIP prefixes never claim the destination");
        }
    }
}
