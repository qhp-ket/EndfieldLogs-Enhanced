using System.Globalization;
using System.Net;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EndfieldLogs.Runtime.Updates;

public sealed record ReleaseUpdate(string Version, DateTimeOffset PublishedAt, Uri Url)
{
    public string Notes { get; init; } = "";
    public UpdateOption[] Options { get; init; } = [];
}

/// <summary>Checking the official stable release never starts a package download.</summary>
public static partial class ReleaseUpdates
{
    public const string Repository = "qhp-ket/EndfieldLogs-Enhanced";
    public static Uri Endpoint { get; } = new($"https://api.github.com/repos/{Repository}/releases/latest");
    private const int Limit = 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    [GeneratedRegex(@"\Av?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z")] private static partial Regex Stable();
    [GeneratedRegex(@"\Av?([0-9]+)\.([0-9]+)\.([0-9]+)(.*)\z")] private static partial Regex Installed();
    [GeneratedRegex(@"(?:Z|[+-][0-9]{2}:[0-9]{2})\z")] private static partial Regex Zone();
    public static ReleaseUpdate? Parse(JsonElement payload, string currentVersion, string ignoredVersion = "") =>
        Parse(payload, currentVersion, ignoredVersion, mirrored: false);

    private static ReleaseUpdate? Parse(JsonElement payload, string currentVersion, string ignoredVersion, bool mirrored)
    {
        ReleaseUpdate? Invalid() => mirrored ? throw new InvalidDataException("镜像返回的版本信息无效") : null;
        if (payload.ValueKind != JsonValueKind.Object) return Invalid();
        bool Flag(string name) => payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        string Text(string name) => payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        if (Flag("draft") || Flag("prerelease")) return Invalid();
        var tag = Text("tag_name"); var match = Stable().Match(tag); var installed = Installed().Match(currentVersion); var published = Text("published_at");
        if (!match.Success || !installed.Success || published.Length == 0 || !Zone().IsMatch(published)) return Invalid();
        if (!DateTimeOffset.TryParse(published, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return Invalid();
        var comparison = 0;
        for (var index = 1; index <= 3 && comparison == 0; index++) comparison = BigInteger.Parse(match.Groups[index].Value, CultureInfo.InvariantCulture).CompareTo(BigInteger.Parse(installed.Groups[index].Value, CultureInfo.InvariantCulture));
        if (comparison < 0 || comparison == 0 && !installed.Groups[4].Value.StartsWith('-') || tag.TrimStart('v') == ignoredVersion.TrimStart('v')) return null;
        var version = tag.TrimStart('v');
        var options = UpdateDownload.Options(payload, tag, version, currentVersion);
        if (mirrored && options.Length == 0) return Invalid();
        return new(version, date, new Uri($"https://github.com/{Repository}/releases/tag/{Uri.EscapeDataString(tag)}"))
        {
            Notes = new string(Text("body").Where(c => !char.IsControl(c) || c == '\n').Take(3000).ToArray()),
            Options = options
        };
    }
    public static async Task<ReleaseUpdate?> CheckAsync(string currentVersion, string ignoredVersion = "",
        CancellationToken token = default, HttpClient? client = null, string mirror = "")
    {
        var host = UpdateDownload.NormalizeMirror(mirror);
        // Automatic checks prefer fresh official metadata. Probe the actual ZIP only on installation.
        string[] sources = host switch
        {
            UpdateDownload.Automatic => ["", .. UpdateDownload.Mirrors],
            "" => [""],
            _ => [host, ""]
        };
        for (var i = 0; ; i++)
        {
            token.ThrowIfCancellationRequested();
            var endpoint = sources[i] == "" ? Endpoint : new Uri($"https://{sources[i]}/{Endpoint.AbsoluteUri}");
            try
            {
                return await QueryAsync(endpoint, currentVersion, ignoredVersion, token, client ?? Client,
                    host == UpdateDownload.Automatic ? 4 : 8).ConfigureAwait(false);
            }
            catch (Exception error) when (i + 1 < sources.Length && !token.IsCancellationRequested &&
                error is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or JsonException)
            {
                // A shared mirror can be rate-limited independently of the user's connection.
            }
        }
    }

    private static async Task<ReleaseUpdate?> QueryAsync(Uri endpoint, string currentVersion, string ignoredVersion,
        CancellationToken token, HttpClient client, int timeoutSeconds)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        request.Headers.Accept.ParseAdd("application/vnd.github+json"); request.Headers.UserAgent.ParseAdd("Endfield-Logs-Enhanced");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        if (endpoint == Endpoint && response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > Limit) throw new InvalidDataException("更新信息过大");
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        using MemoryStream content = new(); var buffer = new byte[16 * 1024];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, deadline.Token).ConfigureAwait(false); if (count == 0) break;
            if (content.Length + count > Limit) throw new InvalidDataException("更新信息过大");
            content.Write(buffer, 0, count);
        }
        using var document = JsonDocument.Parse(content.ToArray());
        return Parse(document.RootElement, currentVersion, ignoredVersion, endpoint != Endpoint);
    }
}
