using System.Text.Json;

namespace EndfieldLogs.Runtime.Updates;

// Compiled into each binary. No writable local contract is loaded at runtime.
internal static class ReleaseFormat
{
    private static readonly JsonElement Format = Load();

    private static JsonElement Load()
    {
        using var stream = typeof(ReleaseFormat).Assembly.GetManifestResourceStream("EndfieldLogs.ReleaseFormat.json")
            ?? throw new InvalidOperationException("缺少发行格式定义");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    internal static string Name(string version, string? from) =>
        Format.GetProperty(from == null ? "full" : "delta").GetString()!
            .Replace("{version}", version).Replace("{from}", from ?? "");

    internal static void Validate(JsonElement data)
    {
        foreach (var field in Format.GetProperty("identity").EnumerateObject())
            UpdateFiles.Require(data.TryGetProperty(field.Name, out var value) && JsonElement.DeepEquals(value, field.Value),
                "不支持的发行格式、产品、平台或安装布局");
    }
}
