using System.Globalization;
using System.Text;

namespace Proofmark.Values;

/// <summary>Writes strings and bytes as literals that read back to the same value.</summary>
internal static class Quoting
{
    /// <summary>A string literal in double quotes, escaping only what must be escaped.</summary>
    public static void String(StringBuilder text, string value) => String(text, value, int.MaxValue);

    private static void String(StringBuilder text, string value, int cap)
    {
        AppendCapped(text, "\"", cap);
        foreach (var c in value)
        {
            if (text.Length >= cap)
            {
                return;
            }

            switch (c)
            {
                case '"':
                    AppendCapped(text, "\\\"", cap);
                    break;
                case '\\':
                    AppendCapped(text, "\\\\", cap);
                    break;
                case '\n':
                    AppendCapped(text, "\\n", cap);
                    break;
                case '\r':
                    AppendCapped(text, "\\r", cap);
                    break;
                case '\t':
                    AppendCapped(text, "\\t", cap);
                    break;
                case < ' ' or '\u007f':
                    AppendCapped(text, "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture), cap);
                    break;
                default:
                    _ = text.Append(c);
                    break;
            }
        }

        AppendCapped(text, "\"", cap);
    }

    /// <summary>A bytes literal: printable ASCII as itself, every other byte as <c>\xHH</c>.</summary>
    public static void Bytes(StringBuilder text, IReadOnlyList<byte> value) => Bytes(text, value, int.MaxValue);

    private static void Bytes(StringBuilder text, IReadOnlyList<byte> value, int cap)
    {
        AppendCapped(text, "b\"", cap);
        for (var i = 0; i < value.Count; i++)
        {
            if (text.Length >= cap)
            {
                return;
            }

            var b = value[i];
            switch (b)
            {
                case (byte)'"':
                    AppendCapped(text, "\\\"", cap);
                    break;
                case (byte)'\\':
                    AppendCapped(text, "\\\\", cap);
                    break;
                case >= (byte)' ' and < 0x7f:
                    _ = text.Append((char)b);
                    break;
                default:
                    AppendCapped(text, "\\x" + b.ToString("x2", CultureInfo.InvariantCulture), cap);
                    break;
            }
        }

        AppendCapped(text, "\"", cap);
    }

    /// <summary>At most 60 characters of a value as written, for messages that quote untrusted input.</summary>
    public static string Bounded(Value value)
    {
        var text = new StringBuilder(61);
        WriteBounded(value, text, 61);
        return text.Length > 60 ? text.ToString(0, 57) + "..." : text.ToString();
    }

    /// <summary>At most 60 characters of a text, ending with an ellipsis when cut.</summary>
    public static string Bounded(string text) => text.Length <= 60 ? text : text.Substring(0, 57) + "...";

    private static void WriteBounded(Value value, StringBuilder text, int cap)
    {
        switch (value)
        {
            case NullValue:
                AppendCapped(text, "null", cap);
                break;
            case BoolValue b:
                AppendCapped(text, b.Truth ? "true" : "false", cap);
                break;
            case IntValue i:
                AppendCapped(text, i.Number.ToString(CultureInfo.InvariantCulture), cap);
                break;
            case UintValue u:
                AppendCapped(text, u.Number.ToString(CultureInfo.InvariantCulture), cap);
                AppendCapped(text, "u", cap);
                break;
            case DoubleValue d:
                AppendCapped(text, DoubleValue.Format(d.Number), cap);
                break;
            case StringValue s:
                String(text, s.Text, cap);
                break;
            case BytesValue b:
                Bytes(text, b.Bytes, cap);
                break;
            case ListValue l:
                AppendCapped(text, "[", cap);
                for (var i = 0; i < l.Items.Count; i++)
                {
                    if (text.Length >= cap)
                    {
                        break;
                    }

                    if (i > 0)
                    {
                        AppendCapped(text, ", ", cap);
                    }

                    WriteBounded(l.Items[i], text, cap);
                }

                AppendCapped(text, "]", cap);
                break;
            case MapValue m:
                AppendCapped(text, "{", cap);
                for (var i = 0; i < m.Entries.Count; i++)
                {
                    if (text.Length >= cap)
                    {
                        break;
                    }

                    if (i > 0)
                    {
                        AppendCapped(text, ", ", cap);
                    }

                    WriteBounded(m.Entries[i].Key, text, cap);
                    AppendCapped(text, ": ", cap);
                    WriteBounded(m.Entries[i].Value, text, cap);
                }

                AppendCapped(text, "}", cap);
                break;
            case ErrorValue e:
                AppendCapped(text, "error(", cap);
                AppendCapped(text, e.Code, cap);
                AppendCapped(text, " ", cap);
                AppendCapped(text, e.Message, cap);
                AppendCapped(text, ")", cap);
                break;
        }
    }

    private static void AppendCapped(StringBuilder text, string value, int cap)
    {
        var count = Math.Max(0, Math.Min(value.Length, cap - text.Length));
        _ = text.Append(value, 0, count);
    }
}
