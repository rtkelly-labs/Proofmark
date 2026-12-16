using System.Globalization;
using System.Text;

namespace Proofmark.Testing.Fakes;

/// <summary>
/// How fakes show calls and values in messages. Values print in house notation until the core's printer can take
/// over; lists and echoes are bounded so input can't flood a log.
/// </summary>
internal static class FakeText
{
    internal const int MaxEcho = 60;
    internal const int MaxListed = 10;

    /// <summary><c>["tea", 2]</c> ──▶ <c>("tea", 2)</c></summary>
    internal static string Arguments(IReadOnlyList<object?> arguments) =>
        "(" + string.Join(", ", arguments.Select(Value)) + ")";

    /// <summary><c>"a\"b"</c> ──▶ <c>"a\"b"</c>, <c>null</c> ──▶ <c>null</c>, <c>true</c> ──▶ <c>true</c>, <c>1.5</c> ──▶ <c>1.5</c></summary>
    internal static string Value(object? value) => value switch
    {
        null => "null",
        string text => Quote(text),
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>Text over 60 characters ──▶ its first 59 and <c>…</c></summary>
    internal static string Bounded(string text) => text.Length <= MaxEcho ? text : string.Concat(text.AsSpan(0, MaxEcho - 1), "…");

    /// <summary><c>[a]</c> ──▶ <c>a</c>; <c>[a, b, c]</c> ──▶ <c>a, b and c</c>; 12 items ──▶ the first 10 and <c>and 2 more</c></summary>
    internal static string List(IReadOnlyList<string> items)
    {
        if (items.Count > MaxListed)
        {
            return string.Join(", ", items.Take(MaxListed)) + $" and {items.Count - MaxListed} more";
        }

        return items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
    }

    /// <summary><c>1</c> ──▶ <c>once</c>, <c>2</c> ──▶ <c>twice</c>, <c>3</c> ──▶ <c>3 times</c></summary>
    internal static string Times(int count) => count switch
    {
        1 => "once",
        2 => "twice",
        _ => count.ToString(CultureInfo.InvariantCulture) + " times",
    };

    private static string Quote(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (var character in text)
        {
            _ = character switch
            {
                '"' => builder.Append("\\\""),
                '\\' => builder.Append("\\\\"),
                '\n' => builder.Append("\\n"),
                '\r' => builder.Append("\\r"),
                '\t' => builder.Append("\\t"),
                _ => builder.Append(character),
            };
        }

        return builder.Append('"').ToString();
    }
}
