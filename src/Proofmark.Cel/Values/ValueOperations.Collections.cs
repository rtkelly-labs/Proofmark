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

    /// <summary>
    /// Whether a regular expression matches anywhere in a string. A pattern that is invalid, or slower than a second, is
    /// an error. Where the runtime has it (.NET 7 and later) the pattern runs on .NET's non-backtracking engine, which
    /// takes time linear in the string and, like CEL's RE2, refuses backreferences, lookarounds and atomic groups.
    /// </summary>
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
            return TranslatePattern(p.Text, out var usesLookaround) is { } translated
                ? Value.Of(Regex.IsMatch(s.Text, translated, usesLookaround ? RegexOptions.CultureInvariant : PatternEngine, limit))
                : Errors.Pattern(p.Text);
        }
        catch (RegexMatchTimeoutException)
        {
            return Errors.PatternTooSlow(p.Text);
        }
        catch (Exception refused) when (refused is ArgumentException or NotSupportedException)
        {
            // The non-backtracking engine refuses what RE2 refuses (a backreference, a lookaround), and a pattern whose
            // automaton would be too large to build, such as (a{100}){100}.
            return Errors.Pattern(p.Text);
        }
    }

    // Adapt ASCII classes, scalar dots and end anchors where .NET regex semantics differ.
    private static string? TranslatePattern(string pattern, out bool usesLookaround)
    {
        usesLookaround = false;
        if (pattern.IndexOfAny(['\\', '$', '.', '(']) < 0)
        {
            return pattern;
        }

        var result = new StringBuilder(pattern.Length);
        var inClass = false;
        var multiline = false;
        var singleline = false;
        var scopes = new Stack<(bool Multiline, bool Singleline)>();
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

                if (!inClass && next is 'b' or 'B')
                {
                    usesLookaround = true;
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

                if (TryFlags(pattern, i, multiline, singleline, out var consumed, out var nextMultiline, out var nextSingleline))
                {
                    if (pattern[i + consumed - 1] == ')')
                    {
                        multiline = nextMultiline;
                        singleline = nextSingleline;
                    }
                    else
                    {
                        scopes.Push((multiline, singleline));
                        multiline = nextMultiline;
                        singleline = nextSingleline;
                    }

                    _ = result.Append(pattern, i, consumed);
                    i += consumed - 1;
                    continue;
                }

                scopes.Push((multiline, singleline));
                _ = result.Append('(');
                continue;
            }

            if (c == ')')
            {
                if (scopes.Count > 0)
                {
                    (multiline, singleline) = scopes.Pop();
                }

                _ = result.Append(')');
                continue;
            }

            if (c == '.')
            {
                // Keep a surrogate pair together under quantifiers without lookarounds so NonBacktracking accepts it.
                _ = result.Append(singleline
                    ? @"(?:[\uD800-\uDBFF][\uDC00-\uDFFF]|[\u0000-\uD7FF\uE000-\uFFFF])"
                    : @"(?:[\uD800-\uDBFF][\uDC00-\uDFFF]|[\u0000-\u0009\u000B-\uD7FF\uE000-\uFFFF])");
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

    private static bool TryFlags(string pattern, int open, bool multiline, bool singleline, out int consumed, out bool nextMultiline, out bool nextSingleline)
    {
        consumed = 0;
        nextMultiline = multiline;
        nextSingleline = singleline;
        var i = open + 1;
        if (i >= pattern.Length || pattern[i] != '?')
        {
            return false;
        }

        i++;
        var start = i;
        var enableM = false;
        var disableM = false;
        var enableS = false;
        var disableS = false;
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
                    disableM = true;
                }
                else
                {
                    enableM = true;
                }
            }
            else if (pattern[i] == 's')
            {
                if (dash)
                {
                    disableS = true;
                }
                else
                {
                    enableS = true;
                }
            }

            i++;
        }

        if (i == start || i >= pattern.Length || pattern[i] is not (')' or ':'))
        {
            return false;
        }

        if (enableM)
        {
            nextMultiline = true;
        }

        if (disableM)
        {
            nextMultiline = false;
        }

        if (enableS)
        {
            nextSingleline = true;
        }

        if (disableS)
        {
            nextSingleline = false;
        }

        consumed = i - open + 1;
        return true;
    }

    /// <summary>
    /// The options patterns run with: <c>RegexOptions.NonBacktracking</c> (1024, which netstandard2.0 does not name)
    /// where the runtime accepts it, so no pattern backtracks exponentially; otherwise the backtracking engine, held to
    /// its time limit.
    /// </summary>
    internal static readonly RegexOptions PatternEngine = Engine(static options => _ = new Regex("a", options));

    /// <summary>The non-backtracking engine if <paramref name="build"/> accepts it, else the backtracking one.</summary>
    internal static RegexOptions Engine(Action<RegexOptions> build)
    {
        const RegexOptions linear = (RegexOptions)1024 | RegexOptions.CultureInvariant;
        try
        {
            build(linear);
            return linear;
        }
        catch (ArgumentOutOfRangeException)
        {
            // .NET Framework and .NET 6 and earlier have no such option.
            return RegexOptions.CultureInvariant;
        }
    }

    /// <summary>How long a pattern may run; in the evaluator, how long all of a run's patterns may run together.</summary>
    internal static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(1);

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
