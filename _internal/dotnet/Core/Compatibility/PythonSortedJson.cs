using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace EndfieldLogs.Core.Compatibility;

/// <summary>Python sorted keys, default or compact separators and ensure_ascii=False.</summary>
public static class PythonSortedJson
{
    public static string Serialize(EvidenceValue value, bool compact = false)
        => new Buffer().Format(value, compact).ToString();

    // Owned by a serial writer. StreamWriter consumes the chunks directly, without
    // materializing the document, child objects or an extra newline as strings.
    internal sealed class Buffer
    {
        private static readonly SearchValues<char> Escaped = SearchValues.Create(
            "\"\\\0\u0001\u0002\u0003\u0004\u0005\u0006\u0007\b\t\n\v\f\r\u000e\u000f" +
            "\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\u001b\u001c\u001d\u001e\u001f");
        private static readonly IComparer<KeyValuePair<string, EvidenceValue>> KeyOrder =
            Comparer<KeyValuePair<string, EvidenceValue>>.Create((a, b) => PythonDisplay.CodePointComparer.Compare(a.Key, b.Key));

        private StringBuilder output = new();
        private List<KeyValuePair<string, EvidenceValue>> fields = [];
        private string comma = ",", colon = ":";

        internal StringBuilder Format(EvidenceValue value, bool compact)
        {
            if (output.Capacity > 64 * 1024) output = new();
            else output.Clear();
            comma = compact ? "," : ", ";
            colon = compact ? ":" : ": ";
            try { Append(value); return output; }
            finally
            {
                fields.Clear();
                if (fields.Capacity > 1024) fields = [];
            }
        }

        private void Append(EvidenceValue value)
        {
            switch (value)
            {
                case EvidenceNull: output.Append("null"); break;
                case EvidenceBoolean flag: output.Append(flag.Value ? "true" : "false"); break;
                case EvidenceInteger number: Integer(number.Value); break;
                case EvidenceReal number:
                    output.Append(double.IsNaN(number.Value) ? "NaN" : double.IsPositiveInfinity(number.Value) ? "Infinity"
                        : double.IsNegativeInfinity(number.Value) ? "-Infinity" : PythonDisplay.Float(number.Value));
                    break;
                case EvidenceText text: Quote(text.Value); break;
                case EvidenceArray array:
                    output.Append('[');
                    for (var i = 0; i < array.Items.Count; ++i)
                    {
                        if (i > 0) output.Append(comma);
                        Append(array.Items[i]);
                    }
                    output.Append(']');
                    break;
                case EvidenceObject obj:
                    output.Append('{');
                    // Nested objects sort only their own slice of this scratch list.
                    var start = fields.Count;
                    foreach (var pair in obj.Fields) fields.Add(pair);
                    var end = fields.Count;
                    if (end - start > 1) fields.Sort(start, end - start, KeyOrder);
                    for (var i = start; i < end; ++i)
                    {
                        if (i > start) output.Append(comma);
                        var pair = fields[i];
                        Quote(pair.Key);
                        output.Append(colon);
                        Append(pair.Value);
                    }
                    fields.RemoveRange(start, end - start);
                    output.Append('}');
                    break;
                default: throw new InvalidDataException("Unsupported effect JSON value");
            }
        }

        private void Integer(BigInteger number)
        {
            Span<char> digits = stackalloc char[32];
            if (number.TryFormat(digits, out var count, provider: CultureInfo.InvariantCulture))
                output.Append(digits[..count]);
            else output.Append(number.ToString(CultureInfo.InvariantCulture));
        }

        private void Quote(ReadOnlySpan<char> text)
        {
            output.Append('"');
            int index;
            while ((index = text.IndexOfAny(Escaped)) >= 0)
            {
                output.Append(text[..index]);
                output.Append(text[index] switch
                {
                    '"' => "\\\"", '\\' => "\\\\", '\b' => "\\b", '\f' => "\\f", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t",
                    var unit => "\\u" + ((int)unit).ToString("x4", CultureInfo.InvariantCulture),
                });
                text = text[(index + 1)..];
            }
            output.Append(text).Append('"');
        }
    }
}
