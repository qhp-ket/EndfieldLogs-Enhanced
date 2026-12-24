using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static EndfieldLogs.Runtime.Updates.UpdateFiles;

namespace EndfieldLogs.Runtime.Updates;

// Only this executable sees the ephemeral public key. No test hook is compiled into the client.
internal static class PublisherKeys
{
    internal static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    internal static readonly string[] Trusted = [Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo())];
}

internal static class Fixtures
{
    internal const string Start = "1.0.0", End = "1.0.1";
    internal const string Added = "licenses/new.txt", Removed = "licenses/old.txt";
    internal const string Unchanged = "_internal/dotnet/host/fxr/10.0.0/hostfxr.dll";

    internal static Dictionary<string, byte[]> Release(string root, string version)
    {
        Dictionary<string, byte[]> files = new()
        {
            [App] = Encoding.UTF8.GetBytes("app-" + version),
            [Helper] = Encoding.UTF8.GetBytes("updater-" + version),
            ["_internal/app/EndfieldLogs-Enhanced.dll"] = Encoding.UTF8.GetBytes(version),
            [Unchanged] = "identical"u8.ToArray(),
            [version == Start ? Removed : Added] = "license"u8.ToArray()
        };
        JsonObject meta = Identity();
        meta["version"] = version;
        meta["files"] = JsonSerializer.SerializeToNode(files.Select(pair => new
        {
            path = pair.Key, bytes = pair.Value.Length, sha256 = Hash(pair.Value)
        }));
        var path = Path.Combine(root, version + ".json");
        File.WriteAllText(path, meta.ToJsonString());
        ReleaseSigning.Sign("manifest", path, PublisherKeys.Key);
        files.Add(Manifest, File.ReadAllBytes(path));
        return files;
    }

    private static JsonObject Identity()
    {
        using var stream = typeof(Fixtures).Assembly.GetManifestResourceStream("EndfieldLogs.ReleaseFormat.json")!;
        return JsonNode.Parse(stream)!["identity"]!.AsObject();
    }

    internal static string Package(string root, Dictionary<string, byte[]> before, Dictionary<string, byte[]> after,
        bool delta, bool wrongDeletion = false)
    {
        var meta = Identity();
        meta["version"] = End;
        meta["from"] = delta ? Start : null;
        meta["base_manifest"] = delta ? Hash(before[Manifest]) : null;
        meta["target_manifest"] = Hash(after[Manifest]);
        string name = AssetName(End, delta ? Start : null);
        string path = Path.Combine(root, name);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (file, data) in after)
            {
                if (delta && file == Unchanged) continue;
                using var entry = zip.CreateEntry(file).Open();
                entry.Write(data);
            }
            if (delta)
            {
                var descriptor = meta.DeepClone();
                descriptor["removed"] = new JsonArray(wrongDeletion ? "notes.txt" : Removed);
                using var entry = zip.CreateEntry("UPDATE.json").Open();
                JsonSerializer.Serialize(entry, descriptor);
            }
        }
        meta["name"] = name;
        meta["bytes"] = new FileInfo(path).Length;
        meta["sha256"] = Hash(File.ReadAllBytes(path));
        File.WriteAllText(path + ".update.json", meta.ToJsonString());
        ReleaseSigning.Sign("package", path + ".update.json", PublisherKeys.Key);
        return path;
    }
}
