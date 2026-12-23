using CsCheck;
using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Runtime;

/// <summary>
/// The runtime equality contract (<see cref="ClaimEquality"/>): what a generated test means by "the call gave what the
/// claim says". Numbers compare by value across .NET types, as CEL's <c>1 == 1.0</c>; strings ordinally; sequences item
/// by item; maps by key; tuples item by item; null only with null; anything else by its own Equals. Laws pin the
/// relation (reflexive, symmetric, number-type blind) and scenarios pin each rule.
/// </summary>
public sealed class EqualityContract
{
    public static TheoryData<string, object?, object?> Equal => new()
    {
        { "int and long", 3, 3L },
        { "int and whole double", 3, 3.0 },
        { "uint and decimal", 3u, 3m },
        { "byte and float", (byte)2, 2f },
        { "ulong beyond long", ulong.MaxValue, (decimal)ulong.MaxValue },
        { "a fraction", 0.5, 0.5f },
        { "strings, ordinal", "sold out", "sold out" },
        { "sequences of any type", new List<int> { 1, 2 }, new List<long> { 1, 2 } },
        { "nested sequences", new List<List<int>> { new() { 1 } }, new List<List<double>> { new() { 1.0 } } },
        { "maps in any order", Cel.Map(("a", 1), ("b", 2)), new Dictionary<string, long> { ["b"] = 2, ["a"] = 1 } },
        { "tuples item by item", (1, "a"), (1L, "a") },
        { "null and null", null, null },
        { "other values by Equals", new Uri("https://example.org/"), new Uri("https://example.org/") },
    };

    public static TheoryData<string, object?, object?> Unequal => new()
    {
        { "different numbers", 3, 4L },
        { "a fraction and an integer", 2.5, 2 },
        { "NaN and NaN", double.NaN, double.NaN },
        { "a number and a string", 1, "1" },
        { "a string and a number", "1", 1 },
        { "strings differing in case", "Sold", "sold" },
        { "a string and its characters", "ab", new List<char> { 'a', 'b' } },
        { "a sequence and a string", new List<char> { 'a', 'b' }, "ab" },
        { "sequences of different length", new List<int> { 1, 2 }, new List<int> { 1 } },
        { "sequences in another order", new List<int> { 1, 2 }, new List<int> { 2, 1 } },
        { "a sequence and a value", new List<int> { 1 }, 1 },
        { "maps of different size", Cel.Map(("a", 1)), Cel.Map(("a", 1), ("b", 2)) },
        { "maps with another key", Cel.Map(("a", 1)), Cel.Map(("b", 1)) },
        { "maps with another value", Cel.Map(("a", 1)), Cel.Map(("a", 2)) },
        { "a map and a sequence", Cel.Map(("a", 1)), new List<int> { 1 } },
        { "tuples of different length", (1, 2), (1, 2, 3) },
        { "tuples with another item", (1, "a"), (1, "b") },
        { "a tuple and a value", (1, 2), 1 },
        { "null and a value", null, 0 },
        { "a value and null", 0, null },
        { "other values by Equals", new Uri("https://example.org/a"), new Uri("https://example.org/b") },
    };

    [Theory]
    [MemberData(nameof(Equal))]
    public void These_are_equal(string rule, object? expected, object? actual) =>
        Assert.True(ClaimEquality.Equal(expected, actual), rule);

    [Theory]
    [MemberData(nameof(Unequal))]
    public void These_are_not_equal(string rule, object? expected, object? actual) =>
        Assert.False(ClaimEquality.Equal(expected, actual), rule);

    [Fact]
    public void A_number_equals_itself_whatever_its_type() =>
        Gen.Long.Sample(n => ClaimEquality.Equal(n, n) && ClaimEquality.Equal(n, (decimal)n) && ClaimEquality.Equal((decimal)n, n));

    [Fact]
    public void Ints_and_doubles_agree_with_CEL() =>
        Gen.Int.Select(Gen.Int).Sample((a, b) => ClaimEquality.Equal(a, (double)b) == (a == b));

    [Fact]
    public void Equality_is_symmetric_on_numbers() =>
        Gen.Double.Select(Gen.Long).Sample((a, b) => ClaimEquality.Equal(a, b) == ClaimEquality.Equal(b, a));

    [Fact]
    public void Equality_is_reflexive_on_sequences_of_strings() =>
        Gen.String.List[0, 5].Sample(items => ClaimEquality.Equal(items, items.ToArray()));
}
