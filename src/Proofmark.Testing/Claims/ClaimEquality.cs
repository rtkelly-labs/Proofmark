using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Proofmark.Testing;

/// <summary>
/// What "equal" means when a generated test compares what a call gave with what its claim says. Claims are written in
/// claim notation, where <c>3</c> is a number and <c>[1, 2]</c> a sequence, so the comparison follows the notation:
/// <code>
/// numbers     3 == 3L == 3.0 == 3u               by value, across .NET number types (as in CEL: 1 == 1.0)
/// strings     "a" == "a"                         ordinal
/// sequences   [1, 2] == new List&lt;long&gt; { 1, 2 }    item by item, in order, any sequence type
/// maps        {"a": 1} == a dictionary           same keys, each value equal; order never counts
/// tuples      (1, "a") == (1L, "a")              item by item
/// null        null == null only
/// other       Some(3) == Some(3)                 the type's own Equals
/// </code>
/// A value whose type has a projection (<see cref="ClaimProjections"/>) is compared as what its projection gives, and
/// an outcome with holes (<see cref="ClaimPattern"/>, <c>Fail(_)</c>) is matched against it.
/// A string is never a sequence of characters, and a number never equals a string.
/// </summary>
public static class ClaimEquality
{
    /// <summary>Whether <paramref name="actual"/> is what the claim says, <paramref name="expected"/>.</summary>
    /// <param name="expected">The claim's value.</param>
    /// <param name="actual">What the call gave.</param>
    /// <returns><see langword="true"/> when the two are equal under the claim notation's rules.</returns>
    public static bool Equal(object? expected, object? actual)
    {
        (expected, actual) = (ClaimProjections.Project(expected), ClaimProjections.Project(actual));
        if (expected is ClaimPattern pattern)
        {
            return pattern.Matches(actual);
        }

        if (expected is null || actual is null)
        {
            return expected is null && actual is null;
        }

        if (Number(expected) is { } left)
        {
            // NaN equals nothing, itself included, as in CEL and IEEE 754.
            return Number(actual) is { } right && left.Equals(right) && left is not double.NaN;
        }

        return expected switch
        {
            string text => actual is string other && string.Equals(text, other, StringComparison.Ordinal),
            IDictionary map => actual is IDictionary other && SameEntries(map, other),
            ITuple tuple => actual is ITuple other && tuple.Length == other.Length
                && Enumerable.Range(0, tuple.Length).All(index => Equal(tuple[index], other[index])),
            IEnumerable items when actual is not string and IEnumerable other => SameItems(items, other),
            _ => expected.Equals(actual),
        };
    }

    /// <summary>
    /// A number as an exact value that compares across types: integers as <see cref="decimal"/> when they fit, and
    /// everything else as <see cref="double"/>. Null for anything that is not a number.
    /// </summary>
    private static object? Number(object value) => value switch
    {
        sbyte or byte or short or ushort or int or uint or long or ulong => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
        float single => Whole(single) ? (decimal)single : (double)single,
        double number => Whole(number) ? (decimal)number : number,
        decimal number => number,
        _ => null,
    };

    // A whole double within decimal's range compares with integers exactly; any other double stays a double.
    private static bool Whole(double number) => Math.Floor(number) == number && Math.Abs(number) < 7.9e27;

    private static bool SameItems(IEnumerable expected, IEnumerable actual)
    {
        var left = expected.Cast<object?>().ToList();
        var right = actual.Cast<object?>().ToList();
        return left.Count == right.Count && left.Zip(right, Equal).All(same => same);
    }

    private static bool SameEntries(IDictionary expected, IDictionary actual)
    {
        if (expected.Count != actual.Count)
        {
            return false;
        }

        var entries = expected.GetEnumerator();
        while (entries.MoveNext())
        {
            var key = entries.Entry.Key;
            var match = actual.Keys.Cast<object>().FirstOrDefault(other => Equal(key, other));
            if (match is null || !Equal(entries.Entry.Value, actual[match]))
            {
                return false;
            }
        }

        return true;
    }
}
