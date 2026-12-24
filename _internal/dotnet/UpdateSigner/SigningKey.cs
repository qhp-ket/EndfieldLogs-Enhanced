using System.Security.Cryptography;
using EndfieldLogs.Runtime.Updates;

internal static class SigningKey
{
    private const DataProtectionScope Scope = DataProtectionScope.CurrentUser;
    private static readonly byte[] Purpose = "EndfieldLogs-Enhanced/UpdateSigner/v1"u8.ToArray();

    public static string Public(ECDsa key) => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

    public static void RequireTrusted(ECDsa key) =>
        UpdateFiles.Require(PublisherKeys.Trusted.Contains(Public(key)), "当前签名公钥未加入信任列表，请先配置公钥并重新构建");

    private static void Create(string path, byte[] encrypted, string extension)
    {
        UpdateFiles.Require(Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase),
            "密钥文件扩展名应为 " + extension);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + extension);
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(encrypted);
            stream.Flush(true);
        }
        try { File.Move(temporary, path); }
        finally { File.Delete(temporary); }
    }

    public static void Store(ECDsa key, string path)
    {
        byte[] raw = key.ExportPkcs8PrivateKey();
        try { Create(path, ProtectedData.Protect(raw, Purpose, Scope), ".dpapi"); }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }

    public static ECDsa Load(string path)
    {
        var key = ECDsa.Create();
        try
        {
            byte[] raw = ProtectedData.Unprotect(UpdateFiles.Read(path, 4096), Purpose, Scope);
            try
            {
                key.ImportPkcs8PrivateKey(raw, out int read);
                UpdateFiles.Require(read == raw.Length && key.KeySize == 256, "签名密钥无效");
            }
            finally { CryptographicOperations.ZeroMemory(raw); }
            return key;
        }
        catch { key.Dispose(); throw; }
    }

    public static void Backup(ECDsa key, string destination, ReadOnlySpan<char> password)
    {
        var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);
        var encrypted = key.ExportEncryptedPkcs8PrivateKey(password, pbe);
        using var check = ECDsa.Create();
        check.ImportEncryptedPkcs8PrivateKey(password, encrypted, out _);
        UpdateFiles.Require(Public(key) == Public(check), "备份验证失败");
        Create(destination, encrypted, ".p8");
    }

    public static void Restore(string backup, string destination, ReadOnlySpan<char> password)
    {
        using var key = ECDsa.Create();
        key.ImportEncryptedPkcs8PrivateKey(password, UpdateFiles.Read(backup, 4096), out _);
        RequireTrusted(key);
        Store(key, destination);
    }

    public static void Prompt(Span<char> buffer, string message, out int length)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            throw new InvalidOperationException("备份和恢复须由本人在交互式终端执行，禁止重定向密码");
        Console.Error.Write(message);
        length = 0;
        while (true)
        {
            var input = Console.ReadKey(intercept: true);
            if (input.Key == ConsoleKey.Enter) break;
            if (input.Key == ConsoleKey.Escape) throw new OperationCanceledException("已取消");
            if (input.Key == ConsoleKey.Backspace)
            {
                if (length > 0) buffer[--length] = default;
            }
            else if (!char.IsControl(input.KeyChar))
            {
                if (length == buffer.Length) throw new ArgumentException("密码过长");
                buffer[length++] = input.KeyChar;
            }
        }
        Console.Error.WriteLine();
        if (length < 12) throw new ArgumentException("备份密码至少需要 12 个字符");
    }
}
