using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

namespace EndfieldLogs.Runtime.Updates;

internal static class Publisher
{
    // The first field authenticates every byte of the original JSON object, including whitespace.
    internal const string Prefix = "{\"release_signature\":\"";
    internal static byte[] Message(string purpose, byte[] data) =>
        [.. Encoding.UTF8.GetBytes("EndfieldLogs-Enhanced/v1/" + purpose + "\n"), .. data];

    internal static JsonDocument Verify(string purpose, byte[] data)
    {
        if (PublisherKeys.Trusted.Length == 0) throw new CryptographicException("当前构建未配置发布公钥，请前往发布页手动更新");
        if (data.Length < Prefix.Length + 90 || !data.AsSpan().StartsWith(Encoding.ASCII.GetBytes(Prefix))
            || data[Prefix.Length + 88] != '"' || data[Prefix.Length + 89] != ',')
            throw new CryptographicException("缺少有效的发布签名");
        var signature = Convert.FromBase64String(Encoding.ASCII.GetString(data, Prefix.Length, 88));
        byte[] body = [(byte)'{', .. data.AsSpan(Prefix.Length + 90)];
        foreach (var pin in PublisherKeys.Trusted)
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pin), out _);
            if (key.KeySize == 256 && key.VerifyData(Message(purpose, body), signature, HashAlgorithmName.SHA256))
                return JsonDocument.Parse(body, new() { AllowDuplicateProperties = false });
        }
        throw new CryptographicException("发布签名验证失败，已停止更新");
    }

    internal static string Field(this JsonElement row, string name) => row.GetProperty(name).GetString() ?? "";
    internal static void Identity(JsonElement data) => ReleaseFormat.Validate(data);
}

public sealed record PackageInfo(string Version, string? From, string? BaseHash, string TargetHash, FileStamp Zip)
{
    public static PackageInfo ReadSigned(byte[] data)
    {
        using var doc = Publisher.Verify("package", data);
        var json = doc.RootElement;
        Publisher.Identity(json);
        var version = json.Field("version"); var target = VersionOrder(version);
        var from = json.GetProperty("from").GetString();
        var previous = json.GetProperty("base_manifest").GetString();
        Require(from == null ? previous == null : VersionOrder(from).CompareTo(target) < 0 && previous?.Length == 64, "差量起始版本不正确");
        var name = AssetName(version, from);
        var size = json.GetProperty("bytes").GetInt64();
        Require(json.Field("name") == name && size is > 0 and <= MaxZip, "更新资产名称或大小不正确");
        return new(version, from, previous, json.Field("target_manifest"), new(name, size, json.Field("sha256")));
    }
}

public sealed record Distribution(string Version, Dictionary<string, FileStamp> Files, string Digest)
{
    public static Distribution Parse(byte[] raw)
    {
        using var doc = Publisher.Verify("manifest", raw);
        var json = doc.RootElement; Publisher.Identity(json);
        var version = json.Field("version"); VersionOrder(version);
        Dictionary<string, FileStamp> files = new(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var row in json.GetProperty("files").EnumerateArray())
        {
            var path = row.Field("path"); ValidatePath(path);
            Require(path is App or "README.zh-CN.md" || path.StartsWith("_internal/", StringComparison.Ordinal)
                || path.StartsWith("licenses/", StringComparison.Ordinal), "文件超出发行范围");
            var item = new FileStamp(path, row.GetProperty("bytes").GetInt64(), row.Field("sha256"));
            Require(files.Count < MaxFiles && item.Size is >= 0 and <= MaxFile && (total += item.Size) <= MaxExpanded
                && item.Hash.Length == 64 && files.TryAdd(path, item), "发行清单文件重复或超限");
        }
        Require(files.ContainsKey(App) && files.ContainsKey(Helper) && files.ContainsKey("_internal/app/EndfieldLogs-Enhanced.dll")
            && files.Keys.Any(p => p.StartsWith("_internal/dotnet/host/fxr/", StringComparison.Ordinal)), "便携版布局不完整");
        files.Add(Manifest, new(Manifest, raw.Length, Hash(raw)));
        return new(version, files, Hash(raw));
    }
}
