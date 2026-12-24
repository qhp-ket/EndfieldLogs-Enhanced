using System.Security.Cryptography;
using EndfieldLogs.Runtime.Updates;

try
{
    switch (args)
    {
        case ["generate", var destination]:
            using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                SigningKey.Store(key, destination);
                using var loaded = SigningKey.Load(destination);
                UpdateFiles.Require(SigningKey.Public(key) == SigningKey.Public(loaded), "密钥回读验证失败");
                Console.WriteLine(SigningKey.Public(loaded));
            }
            break;
        case ["public" or "check", var path]:
            using (var key = SigningKey.Load(path))
            {
                if (args[0] == "check") SigningKey.RequireTrusted(key);
                Console.WriteLine(SigningKey.Public(key));
            }
            break;
        case ["verify", var purpose, var input]:
            ReleaseSigning.Verify(purpose, UpdateFiles.Read(input));
            break;
        case ["sign", var type, var file, var keyPath] when type is "manifest" or "package":
            using (var key = SigningKey.Load(keyPath))
            {
                SigningKey.RequireTrusted(key);
                ReleaseSigning.Sign(type, file, key);
            }
            break;
        case ["backup" or "restore", var source, var target]:
            Span<char> password = stackalloc char[256];
            Span<char> confirmation = stackalloc char[256];
            try
            {
                SigningKey.Prompt(password, "请输入离线备份密码（不回显）：", out int length);
                if (args[0] == "backup")
                {
                    SigningKey.Prompt(confirmation, "再次输入密码：", out int count);
                    UpdateFiles.Require(password[..length].SequenceEqual(confirmation[..count]), "两次密码不一致");
                    using var signing = SigningKey.Load(source);
                    SigningKey.Backup(signing, target, password[..length]);
                }
                else SigningKey.Restore(source, target, password[..length]);
            }
            finally { password.Clear(); confirmation.Clear(); }
            break;
        default:
            Console.Error.WriteLine("generate|public|check <key.dpapi> | sign manifest|package <json> <key.dpapi> | verify manifest|package <json> | backup <key.dpapi> <backup.p8> | restore <backup.p8> <key.dpapi>");
            return 2;
    }
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
