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
/// A lazy sequence is read only as far as it is shown, so its cut ends <c>, and more</c> with no number. Any other value is written by its own <c>ToString()</c>.
/// </summary>
public static class Notation
{
    /// <summary>The most items of a sequence or map that a description shows.</summary>
    public const int MaxItems = 10;

    /// <summary>The most characters of a string that a description quotes.</summary>
    public const int MaxText = 60;

    /// <summary>The value in claim notation, bounded for a message.</summary>
    /// <param name="value">The value to describe.</param>
    public static string Describe(object? value) => ClaimProjections.Project(value) switch
    {
        null => "null",
        string text => Quote(text),
        char c => "'" + c + "'",
        bool b => b ? "true" : "false",
        IDictionary map => Items("{", Entries(map), e => Describe(e.Key) + ": " + Describe(e.Value), map.Count, "}"),
        ITuple tuple => "(" + string.Join(", ", Enumerable.Range(0, tuple.Length).Select(i => Describe(tuple[i]))) + ")",
        IEnumerable items => Items("[", items.Cast<object?>(), Describe, (items as ICollection)?.Count, "]"),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        var other => other.ToString() ?? "",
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

    private static string Quote(string text)
    {
        var cut = text.Length > MaxText;
        var shown = cut ? text[..MaxText] : text;
        var quoted = "\"" + shown.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
        return cut ? quoted + $"… ({text.Length} characters)" : quoted;
    }

    // Read no further than one item past the limit: a claim can give a sequence that never ends.
    private static string Items<T>(string open, IEnumerable<T> items, Func<T, string> describe, int? count, string close)
    {
        var read = items.Take(MaxItems + 1).ToList();
        var more = read.Count <= MaxItems ? "" : count is { } all ? $", and {all - MaxItems} more" : ", and more";
        return open + string.Join(", ", read.Take(MaxItems).Select(describe)) + more + close;
    }
}
