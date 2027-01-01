using System.Buffers.Binary;
using System.Collections;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace EndfieldLogs.Core.Compatibility;

/// <summary>Versioned, derived static-resource cache. Original gzip JSON remains authoritative.
/// Both the source bytes and cache payload must match before any values are materialized.</summary>
internal static class CompiledResource
{
    private sealed class Shape(string[] names)
    {
        internal readonly ReadOnlyCollection<string> Names = Array.AsReadOnly(names);
        internal readonly Dictionary<string, int> Indices = names.Select((name, index) => (name, index))
            .ToDictionary(row => row.name, row => row.index, StringComparer.Ordinal);
    }
    private sealed class Fields(Shape shape, EvidenceValue[] values) : FrozenEvidence.FrozenFields
    {
        public int Count => values.Length;
        public EvidenceValue this[string key] => values[shape.Indices[key]];
        public IEnumerable<string> Keys => shape.Names;
        public IEnumerable<EvidenceValue> Values { get { foreach (var value in values) yield return value; } }
        public bool ContainsKey(string key) => shape.Indices.ContainsKey(key);
        public bool TryGetValue(string key, out EvidenceValue value)
        {
            if (shape.Indices.TryGetValue(key, out var index)) { value = values[index]; return true; }
            value = null!; return false;
        }
        public IEnumerator<KeyValuePair<string, EvidenceValue>> GetEnumerator()
        {
            for (var index = 0; index < values.Length; index++) yield return new(shape.Names[index], values[index]);
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    private static readonly EvidenceInteger[] Integers = Enumerable.Range(-1, 257).Select(value => new EvidenceInteger(value)).ToArray();
    private static readonly EvidenceReal Zero = new(0), NegativeZero = new(-0.0), One = new(1);
    private static readonly EvidenceBoolean True = new(true), False = new(false);

    internal static bool TryRead(string path, ReadOnlySpan<byte> source, [NotNullWhen(true)] out EvidenceValue? value, bool indexEntries = false)
    {
        value = null;
        try
        {
            if (!File.Exists(path)) return false;
            value = Read(File.ReadAllBytes(path), source, indexEntries);
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            // A missing, stale, truncated or damaged derivative never suppresses the original loader.
            return false;
        }
    }

    internal static EvidenceValue Read(byte[] bytes, ReadOnlySpan<byte> source, bool indexEntries = false)
    {
        if (bytes.Length < 72 || !bytes.AsSpan(0, 8).SequenceEqual("EGLRC002"u8)
            || !SHA256.HashData(source).AsSpan().SequenceEqual(bytes.AsSpan(8, 32))
            || !SHA256.HashData(bytes.AsSpan(72)).AsSpan().SequenceEqual(bytes.AsSpan(40, 32)))
            throw new InvalidDataException("Compiled resource signature mismatch");
        return new Reader(bytes).Read(indexEntries);
    }

    private sealed class Reader(byte[] bytes)
    {
        private int position = 72;
        private EvidenceText[] text = [];
        private Shape[] shapes = [];
        private ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > bytes.Length - position) throw new InvalidDataException("Compiled resource is truncated");
            var result = bytes.AsSpan(position, count); position += count; return result;
        }
        private int Count(int minimumBytes = 1)
        {
            var count = BinaryPrimitives.ReadInt32LittleEndian(Take(4));
            if (count < 0 || count > (bytes.Length - position) / minimumBytes) throw new InvalidDataException("Compiled resource count is invalid");
            return count;
        }
        private int Id(int length)
        {
            var id = BinaryPrimitives.ReadInt32LittleEndian(Take(4));
            if ((uint)id >= (uint)length) throw new InvalidDataException("Compiled resource index is invalid");
            return id;
        }
        internal EvidenceValue Read(bool indexEntries)
        {
            text = new EvidenceText[Count(4)];
            for (var index = 0; index < text.Length; index++)
            {
                var units = Take(checked(Count(2) * 2));
                // Raw UTF-16 units retain supplementary characters and lone surrogates.
                string name;
                if (BitConverter.IsLittleEndian) name = new string(MemoryMarshal.Cast<byte, char>(units));
                else
                {
                    var characters = new char[units.Length / 2];
                    for (var unit = 0; unit < characters.Length; unit++)
                        characters[unit] = (char)BinaryPrimitives.ReadUInt16LittleEndian(units[(unit * 2)..]);
                    name = new(characters);
                }
                text[index] = new(name);
            }
            shapes = new Shape[Count(4)];
            for (var index = 0; index < shapes.Length; index++)
            {
                var names = new string[Count(4)];
                HashSet<string> seen = new(StringComparer.Ordinal);
                for (var key = 0; key < names.Length; key++)
                {
                    names[key] = text[Id(text.Length)].Value;
                    if (!seen.Add(names[key])) throw new InvalidDataException("Compiled resource repeats a field");
                }
                shapes[index] = new(names);
            }
            var result = Value(0, indexEntries);
            if (position != bytes.Length) throw new InvalidDataException("Compiled resource contains trailing data");
            return result;
        }
        private ulong Zigzag()
        {
            ulong zigzag = 0;
            for (var shift = 0; shift <= 63; shift += 7)
            {
                var part = Take(1)[0];
                if (shift == 63 && part > 1) throw new InvalidDataException("Compiled resource integer overflow");
                zigzag |= (ulong)(part & 127) << shift;
                if (part < 128) return zigzag;
            }
            throw new InvalidDataException("Compiled resource integer overflow");
        }
        // Walk the existing binary format once. Validate skipped fields and indices
        // just as on a normal read, without building the nested object graph.
        private void Skip(int depth)
        {
            if (depth > 1000) throw new InvalidDataException("Compiled resource nesting limit exceeded");
            switch (Take(1)[0])
            {
                case 0: case 1: case 2: break;
                case 3: Zigzag(); break;
                case 4: Take(Count()); break;
                case 5: Take(8); break;
                case 6: Id(text.Length); break;
                case 7:
                    for (var n = Count(); n > 0; n--) Skip(depth + 1);
                    break;
                case 8:
                    var fields = shapes[Id(shapes.Length)].Names.Count;
                    for (var n = 0; n < fields; n++) Skip(depth + 1);
                    break;
                default: throw new InvalidDataException("Compiled resource tag is invalid");
            }
        }

        private EvidenceValue Entries(int depth)
        {
            if (Take(1)[0] != 8) throw new InvalidDataException("Expected an entry map");
            var shape = shapes[Id(shapes.Length)];
            var offsets = new int[shape.Names.Count];
            for (var i = 0; i < offsets.Length; i++)
            {
                offsets[i] = position;
                Skip(depth + 1);
            }
            // The only shared state is the verified byte buffer and immutable tables.
            return new EvidenceObject(new DeferredEntries(shape.Names, key =>
                new Reader(bytes) { position = offsets[shape.Indices[key]], text = text, shapes = shapes }.Value(depth + 1)));
        }

        private EvidenceValue Value(int depth, bool indexEntries = false)
        {
            if (depth > 1000) throw new InvalidDataException("Compiled resource nesting limit exceeded");
            switch (Take(1)[0])
            {
                case 0: return EvidenceNull.Value;
                case 1: return False;
                case 2: return True;
                case 3:
                    var zigzag = Zigzag();
                    var number = unchecked((long)(zigzag >> 1) ^ -((long)zigzag & 1));
                    return number is >= -1 and <= 255 ? Integers[(int)number + 1] : new EvidenceInteger(number);
                case 4: return new EvidenceInteger(new BigInteger(Take(Count())));
                case 5:
                    var bits = BinaryPrimitives.ReadInt64LittleEndian(Take(8));
                    if (bits == 0x7ff8000000000000) return EvidenceJson.ResourceNaN;
                    var real = BitConverter.Int64BitsToDouble(bits);
                    return real == 0 ? BitConverter.DoubleToInt64Bits(real) < 0 ? NegativeZero : Zero : real == 1 ? One : new EvidenceReal(real);
                case 6: return text[Id(text.Length)];
                case 7:
                    var count = Count();
                    List<EvidenceValue> items = new(count);
                    for (var index = 0; index < count; index++) items.Add(Value(depth + 1));
                    return FrozenEvidence.OwnParsedArray(items);
                case 8:
                    var shape = shapes[Id(shapes.Length)];
                    var values = new EvidenceValue[shape.Names.Count];
                    for (var index = 0; index < values.Length; index++)
                        values[index] = indexEntries && shape.Names[index] == "entries"
                            ? Entries(depth + 1) : Value(depth + 1);
                    return new EvidenceObject(new Fields(shape, values));
                default: throw new InvalidDataException("Compiled resource tag is invalid");
            }
        }
    }
}
