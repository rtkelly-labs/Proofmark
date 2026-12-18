using System.Collections;
using System.Runtime.ExceptionServices;

namespace Proofmark.Testing;

/// <summary>
/// CEL's functions over .NET values, for tests generated from claims: what a claim's <c>size(code)</c>,
/// <c>"a".contains("b")</c>, <c>x in [1, 2]</c> and <c>{"a": 1}</c> mean when the claim runs as C#. Each follows CEL:
/// strings compare ordinally and are measured in Unicode code points. Sizes are <see cref="int"/>, .NET's own count
/// type, so <c>Map(code => size(code))</c> gives the same type as <c>code.Length</c> would.
/// <code>
/// Cel.Size("tea")       --> 3
/// Cel.In(2, [1, 2])     --> true
/// Cel.Map(("a", 1))     --> {"a": 1}
/// </code>
/// </summary>
public static class Cel
{
    /// <summary>
    /// CEL's <c>&amp;&amp;</c>: false when either side is false, even when the other side fails; otherwise true, or the
    /// failure. C#'s <c>&amp;&amp;</c> stops at a left side that throws, where CEL looks at the right side.
    /// <code>
    /// throws &amp;&amp; false   --> false
    /// false &amp;&amp; throws   --> false
    /// throws &amp;&amp; true    --> throws
    /// </code>
    /// </summary>
    /// <param name="left">The left side.</param>
    /// <param name="right">The right side, run only when the left side is not false.</param>
    /// <returns>Whether both sides are true.</returns>
    public static bool And(Func<bool> left, Func<bool> right) => Logic(left, right, decides: false);

    /// <summary>
    /// CEL's <c>||</c>: true when either side is true, even when the other side fails; otherwise false, or the failure.
    /// <code>
    /// throws || true    --> true
    /// true || throws    --> true
    /// throws || false   --> throws
    /// </code>
    /// </summary>
    /// <param name="left">The left side.</param>
    /// <param name="right">The right side, run only when the left side is not true.</param>
    /// <returns>Whether either side is true.</returns>
    public static bool Or(Func<bool> left, Func<bool> right) => Logic(left, right, decides: true);

    /// <summary>CEL's logic: a side equal to <paramref name="decides"/> decides, whatever the other side does.</summary>
    private static bool Logic(Func<bool> left, Func<bool> right, bool decides)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var (first, failed) = Run(left);
        if (failed is null && first == decides)
        {
            return decides;
        }

        if (right() == decides)
        {
            return decides;
        }

        failed?.Throw();
        return !decides;
    }

    private static (bool Value, ExceptionDispatchInfo? Failed) Run(Func<bool> side)
    {
        try
        {
            return (side(), null);
        }
        catch (Exception thrown) when (thrown is not ClaimFailedException)
        {
            return (false, ExceptionDispatchInfo.Capture(thrown));
        }
    }

    /// <summary>The number of Unicode code points in <paramref name="text"/>, as CEL's <c>size</c> counts.</summary>
    /// <param name="text">The string.</param>
    /// <returns><c>"tea"</c> --> 3; <c>"😀"</c> --> 1.</returns>
    public static int Size(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var count = 0;
        for (var i = 0; i < text.Length; i++)
        {
            count++;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
        }

        return count;
    }

    /// <summary>The number of items in <paramref name="items"/>: a list's length, a map's entries, a byte string's bytes.</summary>
    /// <param name="items">The sequence.</param>
    /// <returns><c>[1, 2]</c> --> 2.</returns>
    public static int Size(IEnumerable items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Cast<object?>().Count();
    }

    /// <summary>Whether <paramref name="text"/> contains <paramref name="part"/>, ordinally.</summary>
    /// <param name="text">The string searched.</param>
    /// <param name="part">The string looked for.</param>
    /// <returns><c>"tea".contains("e")</c> --> true.</returns>
    public static bool Contains(string text, string part)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains(part, StringComparison.Ordinal);
    }

    /// <summary>Whether <paramref name="text"/> starts with <paramref name="part"/>, ordinally.</summary>
    /// <param name="text">The string.</param>
    /// <param name="part">The prefix.</param>
    /// <returns><c>"tea".startsWith("te")</c> --> true.</returns>
    public static bool StartsWith(string text, string part)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.StartsWith(part, StringComparison.Ordinal);
    }

    /// <summary>Whether <paramref name="text"/> ends with <paramref name="part"/>, ordinally.</summary>
    /// <param name="text">The string.</param>
    /// <param name="part">The suffix.</param>
    /// <returns><c>"tea".endsWith("ea")</c> --> true.</returns>
    public static bool EndsWith(string text, string part)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.EndsWith(part, StringComparison.Ordinal);
    }

    /// <summary>Whether <paramref name="items"/> holds <paramref name="item"/>, compared as <see cref="ClaimEquality"/> does.</summary>
    /// <typeparam name="T">The item type.</typeparam>
    /// <param name="item">The value looked for.</param>
    /// <param name="items">The list.</param>
    /// <returns><c>2 in [1, 2]</c> --> true.</returns>
    public static bool In<T>(T item, IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Any(other => ClaimEquality.Equal(item, other));
    }

    /// <summary>Whether <paramref name="map"/> has the key <paramref name="key"/>.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="key">The key looked for.</param>
    /// <param name="map">The map.</param>
    /// <returns><c>"a" in {"a": 1}</c> --> true.</returns>
    public static bool In<TKey, TValue>(TKey key, IReadOnlyDictionary<TKey, TValue> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return map.ContainsKey(key);
    }

    /// <summary>CEL's <c>+</c> on ints: the sum, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    public static long Add(long left, long right) => checked(left + right);

    /// <summary>CEL's <c>+</c> on uints: the sum, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    public static ulong Add(ulong left, ulong right) => checked(left + right);

    /// <summary>CEL's <c>+</c> on doubles: the sum, IEEE 754, which never throws.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    public static double Add(double left, double right) => left + right;

    /// <summary>CEL's <c>-</c> on ints: the difference, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The difference.</returns>
    public static long Subtract(long left, long right) => checked(left - right);

    /// <summary>CEL's <c>-</c> on uints: the difference, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The difference.</returns>
    public static ulong Subtract(ulong left, ulong right) => checked(left - right);

    /// <summary>CEL's <c>-</c> on doubles: the difference, IEEE 754, which never throws.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The difference.</returns>
    public static double Subtract(double left, double right) => left - right;

    /// <summary>CEL's <c>*</c> on ints: the product, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    public static long Multiply(long left, long right) => checked(left * right);

    /// <summary>CEL's <c>*</c> on uints: the product, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    public static ulong Multiply(ulong left, ulong right) => checked(left * right);

    /// <summary>CEL's <c>*</c> on doubles: the product, IEEE 754, which never throws.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    public static double Multiply(double left, double right) => left * right;

    /// <summary>CEL's <c>/</c> on ints: the quotient, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The quotient.</returns>
    public static long Divide(long left, long right) => checked(left / right);

    /// <summary>CEL's <c>/</c> on uints: the quotient, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The quotient.</returns>
    public static ulong Divide(ulong left, ulong right) => checked(left / right);

    /// <summary>CEL's <c>/</c> on doubles: the quotient, IEEE 754, which never throws.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The quotient.</returns>
    public static double Divide(double left, double right) => left / right;

    /// <summary>CEL's <c>%</c> on ints: the remainder, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The remainder.</returns>
    public static long Remainder(long left, long right) => checked(left % right);

    /// <summary>CEL's <c>%</c> on uints: the remainder, an error (thrown) where it overflows or divides by zero.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The remainder.</returns>
    public static ulong Remainder(ulong left, ulong right) => checked(left % right);

    /// <summary>CEL's unary <c>-</c> on an int: an error (thrown) for the smallest int, which has no negation.</summary>
    /// <param name="operand">The operand.</param>
    /// <returns>The negation.</returns>
    public static long Negate(long operand) => checked(-operand);

    /// <summary>CEL's unary <c>-</c> on a double.</summary>
    /// <param name="operand">The operand.</param>
    /// <returns>The negation.</returns>
    public static double Negate(double operand) => -operand;

    /// <summary>How <paramref name="left"/> orders against <paramref name="right"/>, ordinally, as CEL orders strings.</summary>
    /// <param name="left">The left string.</param>
    /// <param name="right">The right string.</param>
    /// <returns><c>"a" &lt; "b"</c> --> less than zero.</returns>
    public static int Compare(string left, string right) => string.CompareOrdinal(left, right);

    /// <summary>The two strings joined: CEL's <c>+</c> on strings, which takes only strings.</summary>
    /// <param name="left">The first string.</param>
    /// <param name="right">The second string.</param>
    /// <returns><c>"a" + "b"</c> --> <c>"ab"</c>.</returns>
    public static string Concat(string left, string right) => left + right;

    /// <summary>The two lists joined, in order: CEL's <c>+</c> on lists.</summary>
    /// <typeparam name="T">The item type.</typeparam>
    /// <param name="left">The first list.</param>
    /// <param name="right">The second list.</param>
    /// <returns><c>[1] + [2]</c> --> <c>[1, 2]</c>.</returns>
    public static IReadOnlyList<T> Concat<T>(IEnumerable<T> left, IEnumerable<T> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return [.. left, .. right];
    }

    /// <summary>A map of <paramref name="entries"/>, in order; a repeated key throws, as CEL refuses it.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="entries">The entries, each a key and a value.</param>
    /// <returns><c>{"a": 1}</c> --> a dictionary with one entry.</returns>
    /// <exception cref="ArgumentException">Two entries have the same key.</exception>
    public static Dictionary<TKey, TValue> Map<TKey, TValue>(params (TKey Key, TValue Value)[] entries)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(entries);
        var map = new Dictionary<TKey, TValue>();
        foreach (var (key, value) in entries)
        {
            map.Add(key, value);
        }

        return map;
    }
}
