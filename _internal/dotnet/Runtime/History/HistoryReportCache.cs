using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.History;

/// <summary>Disposable, per-battle analysis results. Only used by background history workers.</summary>
internal sealed class HistoryReportCache(string directory)
{
    private const int Capacity = 128;
    private const long Budget = 256L << 20;
    private readonly ConditionalWeakTable<ResourceFiles, string> resources = new();

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // Match the catalog's file signatures once per resource root, including unpacked development overrides.
    private static string ResourceStamp(ResourceFiles files)
    {
        StringBuilder stamp = new(files.InternalRoot);
        foreach (var root in new[] { files.PathFor("data"), files.PathFor("../endfield_tables/Data/TableCfg") })
        {
            if (!Directory.Exists(root)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", options).OrderBy(file => file.FullName, StringComparer.Ordinal))
                stamp.Append('\n').Append(file.FullName).Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks);
        }
        return Digest(stamp.ToString());
    }

    private string Key(HistoryRecord row, HistoryProfile profile) => Digest(JsonContract.Serialize(new
    {
        Runtime = typeof(HistoryAnalyzer).Module.ModuleVersionId,
        Core = typeof(ResourceFiles).Module.ModuleVersionId,
        Resources = resources.GetValue(profile.Files, ResourceStamp),
        Zone = profile.Zone.ToSerializedString(), profile.Weights, profile.RetainResourceEvidence,
        row.Key, row.IsTrace, row.ReferenceDate, row.SourceStartLine, row.SourceEndLine,
        row.SourceByteStart, row.SourceByteEnd, row.SourcePrefixSha256, row.StructuredSource,
        SourceSignature = row.HasSessionPrefix ? null : row.SourceSignature,
        SessionSource = row.HasSessionPrefix ? null : row.SessionSource,
        Header = row.HasSessionPrefix ? row.SessionSource!.Volumes[0].Header : null
    }));

    private static bool Optional(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or FormatException or ArgumentException or OverflowException or InvalidOperationException
        or NotSupportedException or System.Text.Json.JsonException;

    public EvidenceObject? Read(HistoryRecord row, HistoryProfile profile, bool details, bool touch = true)
    {
        if (!Directory.Exists(directory)) return null;
        try
        {
            var key = Key(row, profile);
            var path = Path.Combine(directory, key + ".report");
            if (!File.Exists(path)) return null;
            EvidenceObject? result;
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (file.Length > Budget) throw new InvalidDataException();
                using var archive = new ZipArchive(file, ZipArchiveMode.Read);
                result = HistoryReportFormat.Read(archive, key, details);
            }
            catch (Exception error) when (error is InvalidDataException or FormatException or EndOfStreamException)
            {
                Delete(path);
                return null;
            }
            if (touch && result is not null)
                try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
                catch (Exception error) when (Optional(error)) { }
            return result;
        }
        catch (Exception error) when (Optional(error)) { return null; }
    }

    // Stage compressed reports, not live object graphs. A broken tail or cancellation
    // invalidates the whole source before any new entry can be observed.
    internal sealed class Writes(HistoryReportCache owner) : IDisposable
    {
        private readonly Queue<(string Temporary, string Path, long Size)> files = new();
        private long bytes;

        internal void Stage(HistoryRecord row, HistoryProfile profile, EvidenceObject summary, EvidenceObject report, CancellationToken token)
        {
            string? temporary = null;
            try
            {
                var key = owner.Key(row, profile);
                var path = owner.PathFor(key);
                temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                HistoryReportFormat.Create(temporary, key, summary, report, token);
                token.ThrowIfCancellationRequested();
                var size = new FileInfo(temporary).Length;
                if (size > Budget) return;
                // A selection can exceed the disk cache limits before its tail
                // has been checked. Bound temporary storage by the same limits.
                while (files.Count >= Capacity || bytes + size > Budget)
                {
                    var discarded = files.Dequeue();
                    Delete(discarded.Temporary);
                    bytes -= discarded.Size;
                }
                files.Enqueue((temporary, path, size));
                bytes += size;
                temporary = null;
            }
            catch (Exception error) when (Optional(error)) { /* A cache failure never fails an analysis. */ }
            finally { if (temporary is not null) Delete(temporary); }
        }

        internal void Commit()
        {
            if (files.Count == 0) return;
            foreach (var (temporary, path, _) in files)
            {
                try { File.Move(temporary, path, overwrite: true); }
                catch (Exception error) when (Optional(error)) { Delete(temporary); }
            }
            files.Clear();
            bytes = 0;
            try { owner.Trim(); }
            catch (Exception error) when (Optional(error)) { }
        }

        public void Dispose() { foreach (var entry in files) Delete(entry.Temporary); }
    }

    private string PathFor(string key)
    {
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, key + ".report");
    }

    private void Trim()
    {
        long bytes = 0;
        var count = 0;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.report")
            .Where(file => file.Name.Length == 64 + ".report".Length && file.Name.AsSpan(0, 64).IndexOfAnyExcept("0123456789abcdef") < 0)
            .OrderByDescending(file => file.LastWriteTimeUtc))
        {
            if (count >= Capacity || bytes + file.Length > Budget) Delete(file.FullName);
            else { count++; bytes += file.Length; }
        }
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (Optional(error)) { }
    }
}
