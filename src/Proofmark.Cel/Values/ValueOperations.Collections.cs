using System.Text;
using System.Text.RegularExpressions;

namespace Proofmark.Values;

public static partial class ValueOperations
{
    /// <summary>The size of a string (in code points), bytes, a list or a map.</summary>
    /// <param name="operand">The operand.</param>
    /// <returns><c>size("héllo") ──▶ 5</c>, <c>size([1, 2]) ──▶ 2</c>, <c>size(1) ──▶ error</c>.</returns>
    public static Value Size(Value operand) => operand switch
    {
        ErrorValue => operand,
        StringValue s => Value.Of((long)CodePoints(s.Text)),
        BytesValue b => Value.Of((long)b.Bytes.Count),
        ListValue l => Value.Of((long)l.Items.Count),
        MapValue m => Value.Of((long)m.Count),
        _ => Errors.Needs("size()", "a string, bytes, a list or a map", operand),
    };

    /// <summary>Membership: an item equal to the value (by <see cref="Equal"/>) in a list, or a key in a map.</summary>
    /// <param name="item">The value looked for.</param>
    /// <param name="container">The list or map.</param>
    /// <returns><c>2 in [1, 2] ──▶ true</c>, <c>"a" in {"a": 1} ──▶ true</c>, <c>1 in 1 ──▶ error</c>.</returns>
    public static Value In(Value item, Value container) => In(item, container, null);

    internal static Value In(Value item, Value container, Action<long>? spend) => Failed(item, container) ?? container switch
    {
        ListValue l => ContainsItem(l, item, spend),
        MapValue m => Value.Of(m.TryGet(item, out _)),
        _ => Errors.Binary("in", item, container),
    };

    private static BoolValue ContainsItem(ListValue list, Value item, Action<long>? spend)
    {
        foreach (var candidate in list.Items)
        {
            spend?.Invoke(1);
            if (ValueStructural.Equal(item, candidate, structural: false, spend))
            {
                return Value.True;
            }
        }

        return Value.False;
    }

    /// <summary>
    /// Indexing: a list by a whole number (an int, a uint, or a double with no fraction), or a map by key. An optional is
    /// indexed as <see cref="OptionalIndex"/> does: <c>optional.of([1])[5] ──▶ optional.none()</c>.
    /// </summary>
    /// <param name="container">The list or map.</param>
    /// <param name="index">The index or key.</param>
    /// <returns><c>[1, 2][1] ──▶ 2</c>, <c>{"a": 1}["a"] ──▶ 1</c>, <c>[1][5] ──▶ error</c>, <c>{}["x"] ──▶ error</c>.</returns>
    public static Value Index(Value container, Value index) => Failed(container, index) ?? container switch
    {
        ListValue l => Position(index) switch
        {
            null => Errors.NotWhole(index),
            var i when i < 0 || i >= l.Items.Count => Errors.OutOfBounds(index, l.Items.Count),
            var i => l.Items[(int)i.Value],
        },
        MapValue m => m.TryGet(index, out var value) ? value : Errors.MissingKey(index),
        OptionalValue o => OptionalIndex(o, index),
        _ => Errors.Needs("'[]'", "a list or a map", container),
    };

    /// <summary>
    /// Field selection, <c>m.f</c>: the value of the map's key <c>"f"</c>. From an optional it chains, as
    /// <see cref="OptionalSelect"/> does: <c>optional.of({}).f ──▶ optional.none()</c>.
    /// </summary>
    /// <param name="operand">The map.</param>
    /// <param name="field">The field name.</param>
    /// <returns><c>{"a": 1}.a ──▶ 1</c>, <c>{}.a ──▶ error</c>, <c>(1).a ──▶ error</c>.</returns>
    public static Value Select(Value operand, string field) => operand switch
    {
        ErrorValue => operand,
        MapValue m => m.TryGet(Value.Of(field), out var value) ? value : Errors.MissingKey(Value.Of(field)),
        OptionalValue o => Chained(o, field, field),
        _ => Errors.Fieldless(operand, field),
    };

    /// <summary>The presence test <c>has(m.f)</c>: whether the map has the key <c>"f"</c>; of an optional, whether it has a value that has one.</summary>
    /// <param name="operand">The map.</param>
    /// <param name="field">The field name.</param>
    /// <returns><c>has({"a": 1}.a) ──▶ true</c>, <c>has({}.a) ──▶ false</c>, <c>has((1).a) ──▶ error</c>.</returns>
    public static Value Has(Value operand, string field) => operand switch
    {
        ErrorValue => operand,
        MapValue m => Value.Of(m.TryGet(Value.Of(field), out _)),
        OptionalValue o => o.Inner is null ? Value.False : Has(o.Inner, field),
        _ => Errors.Fieldless(operand, field),
    };

    /// <summary>Whether a string contains another.</summary>
    /// <param name="text">The string searched.</param>
    /// <param name="part">The string looked for.</param>
    /// <returns><c>"tea".contains("e") ──▶ true</c>.</returns>
    public static Value Contains(Value text, Value part)
        => Text(text, part, "contains()", static (a, b) => a.IndexOf(b, StringComparison.Ordinal) >= 0);

    /// <summary>Whether a string starts with another.</summary>
    /// <param name="text">The string tested.</param>
    /// <param name="prefix">The prefix.</param>
    /// <returns><c>"tea".startsWith("te") ──▶ true</c>.</returns>
    public static Value StartsWith(Value text, Value prefix)
        => Text(text, prefix, "startsWith()", static (a, b) => a.StartsWith(b, StringComparison.Ordinal));

    /// <summary>Whether a string ends with another.</summary>
    /// <param name="text">The string tested.</param>
    /// <param name="suffix">The suffix.</param>
    /// <returns><c>"tea".endsWith("ea") ──▶ true</c>.</returns>
    public static Value EndsWith(Value text, Value suffix)
        => Text(text, suffix, "endsWith()", static (a, b) => a.EndsWith(b, StringComparison.Ordinal));

    /// <summary>Searches a string using the supported subset of regular expressions. Invalid patterns and one-second timeouts return errors.</summary>
    /// <param name="text">The string tested.</param>
    /// <param name="pattern">The regular expression.</param>
    /// <returns><c>"tea".matches("^t.a$") ──▶ true</c>, <c>"tea".matches("(") ──▶ error</c>.</returns>
    public static Value Matches(Value text, Value pattern) => Matches(text, pattern, PatternTimeout);

    internal static Value Matches(Value text, Value pattern, TimeSpan limit)
    {
        if (Failed(text, pattern) is { } failed)
        {
            return failed;
        }

        if (text is not StringValue s || pattern is not StringValue p)
        {
            return Errors.Needs("matches()", "two strings", text is StringValue ? pattern : text);
        }

        try
        {
            return TranslatePattern(p.Text) is { } translated
                ? Value.Of(Regex.IsMatch(s.Text, translated, RegexOptions.CultureInvariant, limit))
                : Errors.Pattern(p.Text);
        }
        catch (RegexMatchTimeoutException)
        {
            return Errors.PatternTooSlow(p.Text);
        }
        catch (ArgumentException)
        {
            return Errors.Pattern(p.Text);
        }
    }

    // Adapt ASCII classes, scalar dots and end anchors where .NET regex semantics differ.
    private static string? TranslatePattern(string pattern)
    {
        if (pattern.IndexOfAny(['\\', '$', '.', '(']) < 0)
        {
            return pattern;
        }

        var result = new StringBuilder(pattern.Length);
        var inClass = false;
        var multiline = false;
        var scopes = new Stack<bool>();
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '\\' && i + 1 < pattern.Length)
            {
                var next = pattern[++i];
                if (!inClass && next is 'k' or >= '1' and <= '9')
                {
                    return null;
                }

                var replacement = next switch
                {
                    'b' when !inClass => @"(?-i:(?<![0-9A-Za-z_])(?=[0-9A-Za-z_])|(?<=[0-9A-Za-z_])(?![0-9A-Za-z_]))",
                    'B' when !inClass => @"(?-i:(?<![0-9A-Za-z_])(?![0-9A-Za-z_])|(?<=[0-9A-Za-z_])(?=[0-9A-Za-z_]))",
                    'd' => inClass ? "0-9" : "[0-9]",
                    'D' => inClass ? "\u0000-\u002F\u003A-\uFFFF" : "[^0-9]",
                    'w' => inClass ? "0-9A-Za-z_" : "[0-9A-Za-z_]",
                    'W' => inClass ? "\u0000-\u002F\u003A-\u0040\u005B-\u005E\u0060\u007B-\uFFFF" : "[^0-9A-Za-z_]",
                    's' => inClass ? "\t\n\f\r " : "[\t\n\f\r ]",
                    'S' => inClass ? "\u0000-\u0008\u000B\u000E-\u001F\u0021-\uFFFF" : "[^\t\n\f\r ]",
                    _ => null,
                };
                if (replacement is not null)
                {
                    _ = result.Append(replacement);
                }
                else
                {
                    _ = result.Append('\\').Append(next);
                }

                continue;
            }

            if (inClass)
            {
                if (c == ']')
                {
                    inClass = false;
                }

                _ = result.Append(c);
                continue;
            }

            if (c == '[')
            {
                inClass = true;
                _ = result.Append('[');
                if (i + 1 < pattern.Length && pattern[i + 1] == '^')
                {
                    _ = result.Append(pattern[++i]);
                }

                if (i + 1 < pattern.Length && pattern[i + 1] == ']')
                {
                    _ = result.Append(pattern[++i]);
                }

                continue;
            }

            if (c == '(')
            {
                if (i + 2 < pattern.Length && pattern[i + 1] == '?' &&
                    (pattern[i + 2] is '=' or '!' || (pattern[i + 2] == '<' && i + 3 < pattern.Length && pattern[i + 3] is '=' or '!')))
                {
                    return null;
                }

                if (TryFlags(pattern, i, multiline, out var consumed, out var nextMultiline))
                {
                    if (pattern[i + consumed - 1] == ')')
                    {
                        multiline = nextMultiline;
                    }
                    else
                    {
                        scopes.Push(multiline);
                        multiline = nextMultiline;
                    }

                    _ = result.Append(pattern, i, consumed);
                    i += consumed - 1;
                    continue;
                }

                scopes.Push(multiline);
                _ = result.Append('(');
                continue;
            }

            if (c == ')')
            {
                if (scopes.Count > 0)
                {
                    multiline = scopes.Pop();
                }

                _ = result.Append(')');
                continue;
            }

            if (c == '.')
            {
                // Keep a surrogate pair together under quantifiers and preserve the current single-line flag.
                _ = result.Append(@"(?:[\uD800-\uDBFF][\uDC00-\uDFFF]|(?![\uD800-\uDFFF]).)");
                continue;
            }

            if (c == '$')
            {
                _ = result.Append(multiline ? "$" : "\\z");
                continue;
            }

            _ = result.Append(c);
        }

        return result.ToString();
    }

    private static bool TryFlags(string pattern, int open, bool multiline, out int consumed, out bool nextMultiline)
    {
        consumed = 0;
        nextMultiline = multiline;
        var i = open + 1;
        if (i >= pattern.Length || pattern[i] != '?')
        {
            return false;
        }

        i++;
        var start = i;
        var enable = false;
        var disable = false;
        var dash = false;
        while (i < pattern.Length && (char.IsLetter(pattern[i]) || pattern[i] == '-'))
        {
            if (pattern[i] == '-')
            {
                dash = true;
            }
            else if (pattern[i] == 'm')
            {
                if (dash)
                {
                    disable = true;
                }
                else
                {
                    enable = true;
                }
            }

            i++;
        }

        if (i == start || i >= pattern.Length || pattern[i] is not (')' or ':'))
        {
            return false;
        }

        if (enable)
        {
            nextMultiline = true;
        }

        if (disable)
        {
            nextMultiline = false;
        }

        consumed = i - open + 1;
        return true;
    }

    private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(1);

    private static Value Text(Value text, Value part, string function, Func<string, string, bool> test)
        => Failed(text, part) ?? (text, part) switch
        {
            (StringValue a, StringValue b) => Value.Of(test(a.Text, b.Text)),
            _ => Errors.Needs(function, "two strings", text is StringValue ? part : text),
        };

    private static long? Position(Value index) => index switch
    {
        IntValue i => i.Number,
        // Stryker disable once all : any uint past the int range is out of bounds, clamped or wrapped negative
        UintValue u => u.Number > long.MaxValue ? long.MaxValue : (long)u.Number,
        DoubleValue d when !double.IsInfinity(d.Number) && Math.Truncate(d.Number) == d.Number => (long)Math.Max(-9.2e18, Math.Min(9.2e18, d.Number)),
        _ => null,
    };

    internal static int CodePoints(string text)
    {
        var count = text.Length;
        for (var i = 0; i + 1 < text.Length; i++)
        {
            if (char.IsSurrogatePair(text[i], text[i + 1]))
            {
                count--;
                // Stryker disable once Statement : a low surrogate never starts a pair, so not skipping it counts the same
                i++;
            }
        }

        return count;
    }
}
