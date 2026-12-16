using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Proofmark.Testing;

/// <summary>
/// Writes a .NET value in claim notation, for failure messages. Echo is bounded: a sequence shows at most 10 items and
/// a string at most 60 characters, so a large value can't flood a log or a PR comment.
/// <code>
/// null                 ──▶ null
/// "sold out"           ──▶ "sold out"
/// true                 ──▶ true
/// 2.5                  ──▶ 2.5
/// [1, 2, 3]            ──▶ [1, 2, 3]
/// (1, "a")             ──▶ (1, "a")
/// {"a": 1}             ──▶ {"a": 1}
/// 1..12                ──▶ [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, and 2 more]
/// </code>
/// Any other value is written by its own <c>ToString()</c>.
/// </summary>
public static class Notation
{
    /// <summary>The most items of a sequence or map that a description shows.</summary>
    public const int MaxItems = 10;

    /// <summary>The most characters of a string that a description quotes.</summary>
    public const int MaxText = 60;

    /// <summary>The value in claim notation, bounded for a message.</summary>
    /// <param name="value">The value to describe.</param>
    public static string Describe(object? value) => Write(value, bounded: true);

    /// <summary>The value in claim notation written in full, for comparing values, never for a message.</summary>
    internal static string Full(object? value) => Write(value, bounded: false);

    private static string Write(object? value, bool bounded) => value switch
    {
        null => "null",
        string text => Quote(text, bounded),
        char c => "'" + c + "'",
        bool b => b ? "true" : "false",
        IDictionary map => Items("{", Entries(map).Select(e => Write(e.Key, bounded) + ": " + Write(e.Value, bounded)), "}", bounded),
        ITuple tuple => "(" + string.Join(", ", Enumerable.Range(0, tuple.Length).Select(i => Write(tuple[i], bounded))) + ")",
        IEnumerable items => Items("[", items.Cast<object?>().Select(item => Write(item, bounded)), "]", bounded),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>
    /// A list of things in prose, bounded: <c>(1)</c>, <c>(1) and (2)</c>, <c>(1), (2) and (3)</c>.
    /// </summary>
    internal static string Prose(IReadOnlyList<string> items)
    {
        var shown = items.Take(MaxItems).ToList();
        var more = items.Count - shown.Count;
        return more > 0 ? string.Join(", ", shown) + $" and {more} more"
            : shown.Count == 1 ? shown[0]
            : string.Join(", ", shown.Take(shown.Count - 1)) + " and " + shown[^1];
    }

    private static IEnumerable<DictionaryEntry> Entries(IDictionary map)
    {
        var entries = map.GetEnumerator();
        while (entries.MoveNext())
        {
            yield return entries.Entry;
        }
    }

    private static string Quote(string text, bool bounded)
    {
        var cut = bounded && text.Length > MaxText;
        var shown = cut ? text[..MaxText] : text;
        var quoted = "\"" + shown.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
        return cut ? quoted + $"… ({text.Length} characters)" : quoted;
    }

    private static string Items(string open, IEnumerable<string> items, string close, bool bounded)
    {
        var all = items.ToList();
        var cut = bounded && all.Count > MaxItems;
        return open + string.Join(", ", cut ? all.Take(MaxItems) : all) + (cut ? $", and {all.Count - MaxItems} more" : "") + close;
    }
}
