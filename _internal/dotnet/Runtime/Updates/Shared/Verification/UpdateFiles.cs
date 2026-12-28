using System.Security.Cryptography;
using System.Text.Json;

namespace EndfieldLogs.Runtime.Updates;

public sealed record FileStamp(string Path, long Size, string Hash)
{
    public bool Matches(string file)
    {
        if (!File.Exists(file) || new FileInfo(file).Length != Size) return false;
        using var stream = File.OpenRead(file);
        return Hash == UpdateFiles.Hash(stream);
    }
}

public static class UpdateFiles
{
    public const string App = "EndfieldLogs-Enhanced.exe", Manifest = "BUILD-MANIFEST.json",
        Helper = "_internal/updater/EndfieldLogs.Updater.exe", Work = ".endfield-update";
    public static bool Configured => PublisherKeys.Trusted.Length > 0;
    public const int MaxManifest = 8 << 20, MaxFiles = 12000, MaxFile = 256 << 20, MaxZip = 384 << 20;
    public const long MaxExpanded = 1024L << 20;
    public static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));
    public static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    public static string AssetName(string version, string? from = null) =>
        ReleaseFormat.Name(version, from);

    public static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }

    // At the same numeric version alpha precedes stable. Discovery still selects stable releases.
    internal static (Version Number, bool IsStable) VersionOrder(string text)
    {
        const string suffix = "-alpha";
        var alpha = text.EndsWith(suffix, StringComparison.Ordinal);
        var number = alpha ? text[..^suffix.Length] : text;
        if (!Version.TryParse(number, out var version) || version.Build < 0 || version.ToString(3) != number)
            throw new InvalidDataException("更新版本号无效");
        return (version, !alpha);
    }

    private static readonly char[] InvalidNames = Path.GetInvalidFileNameChars();
    public static void ValidatePath(string path)
    {
        Require(path.Length is > 0 and <= 500 && !path.Contains('\\') && !path.Contains('~'), "更新路径无效");
        foreach (string part in path.Split('/'))
        {
            Require(part.Length is > 0 and <= 255 && part.IndexOfAny(InvalidNames) < 0
                && !part.EndsWith('.') && !part.EndsWith(' ') && !part.Equals(".dev-gui", StringComparison.OrdinalIgnoreCase),
                "更新路径包含非法名称");
            var name = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            Require(name is not ("AUX" or "NUL" or "CON" or "PRN" or "CONIN$" or "CONOUT$")
                && !(name.Length == 4 && name[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(name[3])), "不能更新设备路径");
        }
    }

    public static void NoLinks(string path)
    {
        try { Require(!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint), "更新目录中存在链接或联接点"); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    public static string Inside(string root, string relative)
    {
        ValidatePath(relative);
        var result = root;
        NoLinks(result);
        foreach (var part in relative.Split('/')) { result = Path.Combine(result, part); NoLinks(result); }
        return result;
    }

    public static void Root(string root)
    {
        Require(Path.IsPathFullyQualified(root) && !root.StartsWith(@"\\") && Path.GetPathRoot(root) != root,
            "请选择本地磁盘中的便携版目录");
        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent) NoLinks(dir.FullName);
    }

    public static byte[] Read(string path, int limit = MaxManifest)
    {
        using var input = File.OpenRead(path);
        Require(input.Length is > 0 && input.Length <= limit, "更新信息长度异常");
        var data = new byte[input.Length]; input.ReadExactly(data); return data;
    }

    public static void Save(string path, byte[] data, bool overwrite = true)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (FileStream stream = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(data); stream.Flush(true); }
            File.Move(temp, path, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Space(string root, long needed)
    {
        if (new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace < needed + (32L << 20))
            throw new IOException("更新空间不足，请释放磁盘空间后重试");
    }
}
