using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.History;

/// <summary>The list and overlay can read just the small entry, without inflating timeline evidence.</summary>
internal static class HistoryReportFormat
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static int Limit(bool details) => details ? 64 << 20 : 4 << 20;
    private static string Name(string key, bool details) => key + (details ? "/report.json" : "/summary.json");

    public static EvidenceObject? Read(ZipArchive archive, string key, bool details)
    {
        if (details && archive.Entries.Count == 1 && archive.GetEntry(Name(key, false)) is not null) return null;
        var entry = archive.GetEntry(Name(key, details)) ?? throw new InvalidDataException();
        if (entry.Length <= 0 || entry.Length > Limit(details)) throw new InvalidDataException();
        using var input = entry.Open();
        var bytes = new byte[(int)entry.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1 || entry.Comment != Convert.ToHexStringLower(SHA256.HashData(bytes)))
            throw new InvalidDataException();
        if (EvidenceJson.ParseReadOnly(Utf8.GetString(bytes)) is not EvidenceObject result ||
            result.Get("battle") is not EvidenceObject || result.Get("participants") is not EvidenceArray ||
            details && result.Get("timeline_events") is not EvidenceArray) throw new InvalidDataException();
        return result;
    }

    private sealed class EntryTooLargeException : IOException;

    public static void Create(string temporary, string key, EvidenceObject summary, EvidenceObject report, CancellationToken token)
    {
        using var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);
            Write(archive, key, false, summary, token);
            Write(archive, key, true, report, token);
        }
        catch (EntryTooLargeException)
        {
            // A long encounter may still have a small, useful overlay summary.
            file.SetLength(0);
            using var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);
            Write(archive, key, false, summary, token);
        }
    }

    private static void Write(ZipArchive archive, string key, bool details, EvidenceObject value, CancellationToken token)
    {
        var entry = archive.CreateEntry(Name(key, details), CompressionLevel.Fastest);
        using var hash = SHA256.Create();
        using (var output = new CryptoStream(entry.Open(), hash, CryptoStreamMode.Write))
        using (var writer = new Utf8JsonWriter(output, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            WriteValue(writer, value, Limit(details), token);
            writer.Flush();
            if (writer.BytesCommitted > Limit(details)) throw new EntryTooLargeException();
        }
        entry.Comment = Convert.ToHexStringLower(hash.Hash!);
    }

    // Preserve field order, arbitrary-width IDs, integral-valued floats and named float constants.
    private static void WriteValue(Utf8JsonWriter writer, EvidenceValue value, int limit, CancellationToken token)
    {
        if (writer.BytesPending >= 64 * 1024)
        {
            token.ThrowIfCancellationRequested();
            writer.Flush();
            if (writer.BytesCommitted > limit) throw new EntryTooLargeException();
        }
        switch (value)
        {
            case EvidenceObject obj:
                writer.WriteStartObject();
                foreach (var (name, child) in obj.Fields)
                {
                    writer.WritePropertyName(name);
                    WriteValue(writer, child, limit, token);
                }
                writer.WriteEndObject();
                break;
            case EvidenceArray array:
                writer.WriteStartArray();
                foreach (var child in array.Items) WriteValue(writer, child, limit, token);
                writer.WriteEndArray();
                break;
            case EvidenceText text:
                // Never let the JSON writer silently substitute U+FFFD for malformed UTF-16.
                if (text.Value.AsSpan().IndexOfAnyInRange('\ud800', '\udfff') >= 0) Utf8.GetByteCount(text.Value);
                writer.WriteStringValue(text.Value);
                break;
            case EvidenceBoolean flag: writer.WriteBooleanValue(flag.Value); break;
            case EvidenceNull: writer.WriteNullValue(); break;
            case EvidenceInteger integer when integer.Value >= long.MinValue && integer.Value <= long.MaxValue:
                writer.WriteNumberValue((long)integer.Value);
                break;
            default: writer.WriteRawValue(PythonSortedJson.Serialize(value), skipInputValidation: true); break;
        }
    }
}
