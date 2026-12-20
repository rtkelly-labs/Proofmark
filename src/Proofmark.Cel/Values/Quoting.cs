using System.Globalization;
using System.Text;

namespace Proofmark.Values;

/// <summary>Writes strings and bytes as literals that read back to the same value.</summary>
internal static class Quoting
{
    /// <summary>A string literal in double quotes, escaping only what must be escaped.</summary>
    public static void String(StringBuilder text, string value)
    {
        _ = text.Append('"');
        foreach (var c in value)
        {
            _ = c switch
            {
                '"' => text.Append("\\\""),
                '\\' => text.Append("\\\\"),
                '\n' => text.Append("\\n"),
                '\r' => text.Append("\\r"),
                '\t' => text.Append("\\t"),
                < ' ' or '\u007f' => text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)),
                _ => text.Append(c),
            };
        }

        _ = text.Append('"');
    }

    /// <summary>A bytes literal: printable ASCII as itself, every other byte as <c>\xHH</c>.</summary>
    public static void Bytes(StringBuilder text, IReadOnlyList<byte> value)
    {
        _ = text.Append("b\"");
        foreach (var b in value)
        {
            _ = b switch
            {
                (byte)'"' => text.Append("\\\""),
                (byte)'\\' => text.Append("\\\\"),
                >= (byte)' ' and < 0x7f => text.Append((char)b),
                _ => text.Append("\\x").Append(b.ToString("x2", CultureInfo.InvariantCulture)),
            };
        }

        _ = text.Append('"');
    }

    /// <summary>At most 60 characters of a value as written, for messages that quote untrusted input.</summary>
    public static string Bounded(Value value) => Bounded(value.ToString());

    /// <summary>At most 60 characters of a text, ending with an ellipsis when cut.</summary>
    public static string Bounded(string text) => text.Length <= 60 ? text : text.Substring(0, 57) + "...";
}
