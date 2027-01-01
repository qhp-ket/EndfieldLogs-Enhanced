using System.Collections;
using System.IO.Compression;
using System.Text.Json;

namespace EndfieldLogs.Core.Compatibility;

/// <summary>Only the immutable index and packed bytes are shared before the first lookup.</summary>
internal sealed class DeferredEntries : FrozenEvidence.FrozenFields
{
    private readonly Dictionary<string, Lazy<EvidenceValue>> entries;
    internal DeferredEntries(IEnumerable<string> names, Func<string, EvidenceValue> read)
        => entries = names.ToDictionary(key => key, key => new Lazy<EvidenceValue>(() => read(key)), StringComparer.Ordinal);

    public int Count => entries.Count;
    internal int LoadedCount => entries.Values.Count(entry => entry.IsValueCreated);
    public EvidenceValue this[string key] => entries[key].Value;
    public IEnumerable<string> Keys => entries.Keys;
    public IEnumerable<EvidenceValue> Values => entries.Values.Select(entry => entry.Value);
    public bool ContainsKey(string key) => entries.ContainsKey(key);
    public bool TryGetValue(string key, out EvidenceValue value)
    {
        if (entries.TryGetValue(key, out var entry)) { value = entry.Value; return true; }
        value = null!;
        return false;
    }
    public IEnumerator<KeyValuePair<string, EvidenceValue>> GetEnumerator() =>
        entries.Select(pair => new KeyValuePair<string, EvidenceValue>(pair.Key, pair.Value.Value)).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // A development tree can lack a current .egr. Split the canonical UTF-8 document
    // once and keep independent compressed slices, not a 55 MiB decompression buffer.
    internal static EvidenceValue FromJson(Memory<byte> json)
    {
        try
        {
            // Some official durations are bare Infinity. The standard JSON
            // tokenizer accepts an overflowing exponent with the same double value.
            if (!System.Text.Unicode.Utf8.IsValid(json.Span)) return JsonByteEncoding.ParseReadOnly(json);
            NormalizeInfinity(json.Span);
            var reader = new Utf8JsonReader(json.Span, new JsonReaderOptions { MaxDepth = 1000 });
            if (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
            {
                Dictionary<string, EvidenceValue> fields = new(StringComparer.Ordinal);
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    var key = reader.GetString()!;
                    if (!reader.Read()) throw new JsonException();
                    var start = (int)reader.TokenStartIndex;
                    if (key == "entries" && reader.TokenType == JsonTokenType.StartObject)
                        fields[key] = new EvidenceObject(Index(ref reader, json.Span));
                    else
                    {
                        reader.Skip();
                        fields[key] = EvidenceJson.ParseReadOnlyUtf8(json[start..(int)reader.BytesConsumed]);
                    }
                }
                if (reader.TokenType == JsonTokenType.EndObject && !reader.Read())
                    return FrozenEvidence.TakeOwnership(new EvidenceObject(fields));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Compatibility reader also supports other encodings and named floats.
        }
        return JsonByteEncoding.ParseReadOnly(json);
    }

    private static void NormalizeInfinity(Span<byte> json)
    {
        if (json.IndexOf("Infinity"u8) < 0) return;
        var quoted = false;
        while (!json.IsEmpty)
        {
            var at = json.IndexOfAny((byte)'"', (byte)'\\', (byte)'I');
            if (at < 0) return;
            json = json[at..];
            if (json[0] == '"') quoted = !quoted;
            else if (json[0] == '\\' && quoted && json.Length > 1) json = json[1..];
            else if (!quoted && json.StartsWith("Infinity"u8)) "1e999999"u8.CopyTo(json);
            json = json[1..];
        }
    }

    private static DeferredEntries Index(ref Utf8JsonReader reader, ReadOnlySpan<byte> json)
    {
        Dictionary<string, (byte[] Bytes, int Size)> blocks = new(StringComparer.Ordinal);
        byte[] scratch = [];
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString()!;
            if (!reader.Read()) throw new JsonException();
            var start = (int)reader.TokenStartIndex;
            reader.Skip();
            var slice = json[start..(int)reader.BytesConsumed];
            var capacity = BrotliEncoder.GetMaxCompressedLength(slice.Length);
            if (scratch.Length < capacity) scratch = new byte[capacity];
            if (!BrotliEncoder.TryCompress(slice, scratch, out var written, quality: 1, window: 18))
                throw new InvalidDataException("Cannot pack resource entry");
            blocks[key] = (scratch[..written], slice.Length);
        }
        if (reader.TokenType != JsonTokenType.EndObject) throw new JsonException();
        EvidenceJson.ReadOnlyContext context = new();
        return new(blocks.Keys, key =>
        {
            var (packed, length) = blocks[key];
            var bytes = new byte[length];
            if (!BrotliDecoder.TryDecompress(packed, bytes, out var written) || written != length)
                throw new InvalidDataException("Invalid packed resource entry");
            lock (context) return context.ParseUtf8(bytes);
        });
    }
}
