using System.Globalization;
using CsCheck;
using Proofmark.Values;
using Xunit;
using Ops = Proofmark.Values.ValueOperations;

namespace Proofmark.Cel.Tests;

/// <summary>Fuzzing for values, quoting, equality and regex pattern translation.</summary>
public sealed class ValuesFuzz
{
    private static readonly Gen<Value> Leaves = Gen.OneOf(
        Gen.Const(Value.Null),
        Gen.Bool.Select(Value.Of),
        Gen.Long.Select(Value.Of),
        Gen.ULong.Select(Value.Of),
        Gen.Double.Where(static d => !double.IsNaN(d) && !double.IsInfinity(d)).Select(Value.Of),
        Gen.String.Select(Value.Of),
        Gen.Byte.Array[0, 6].Select(static b => Value.OfBytes(b)),
        Gen.Const<Value>(Value.Error("PM0302", "1 / 0 divides by zero")));

    private static readonly Gen<Value> Values = Gen.OneOf<Value>(
        Leaves,
        Gen.Select(Leaves.Array[0, 3], static items => (Value)Value.List(items)),
        Gen.Select(Leaves.Array[0, 3], static items => (Value)Value.Map(items.Select((item, index) =>
            new KeyValuePair<Value, Value>(Value.Of(index.ToString(CultureInfo.InvariantCulture)), item)))));

    private static Gen<string> Any(params string[] pieces) => Gen.OneOf(pieces.Select(Gen.Const).ToArray());

    private static readonly Gen<string> Patterns = Any("\\", "[", "]", "(", ")", "?", "m", "-", ":", "$", "^", ".", "*", "+", "a", "\n", "i", " ")
        .Array[0, 12].Select(static parts => string.Concat(parts));

    private static readonly Gen<string> Texts = Gen.Char.Array[0, 8].Select(static chars => new string(chars));

    [Fact]
    public void Bounded_rendering_matches_full_rendering_for_random_values()
        => Values.Sample(static value => Assert.Equal(Quoting.Bounded(value.ToString()), Quoting.Bounded(value)), iter: 2000);

    [Fact]
    public void Equality_and_inequality_are_complementary_and_symmetric_beyond_errors()
        => Gen.Select(Values, Values).Sample(
            static (left, right) =>
            {
                var equal = Ops.Equal(left, right);
                var notEqual = Ops.NotEqual(left, right);
                Assert.NotNull(equal);
                Assert.NotNull(notEqual);
                if (left is ErrorValue || right is ErrorValue)
                {
                    _ = Assert.IsType<ErrorValue>(equal);
                    _ = Assert.IsType<ErrorValue>(notEqual);
                    return;
                }

                Assert.Equal(equal, Ops.Equal(right, left));
                Assert.NotEqual(equal, notEqual);
            },
            iter: 2000);

    [Fact]
    public void Random_patterns_never_throw_through_matches()
        => Gen.Select(Patterns, Texts).Sample(
            static (pattern, text) =>
            {
                var result = Ops.Matches(Value.Of(text), Value.Of(pattern), TimeSpan.FromMilliseconds(20));
                Assert.NotNull(result);
                if (result is ErrorValue error)
                {
                    Assert.True(error.Code is "PM0310" or "PM0311", error.ToString());
                }
            },
            iter: 1000);

    [Fact]
    public void Bounded_rendering_stops_before_traversing_a_large_value()
    {
        var shared = Value.List(Value.Of(0L));
        for (var i = 0; i < 20; i++)
        {
            shared = Value.List(shared, shared);
        }

        var largeString = Value.Of(new string('a', 1_000_000));
        _ = Quoting.Bounded(largeString);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var rendered = Quoting.Bounded(shared);
        var text = Quoting.Bounded(largeString);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(60, rendered.Length);
        Assert.EndsWith("...", rendered, StringComparison.Ordinal);
        Assert.Equal(60, text.Length);
        Assert.True(allocated < 100_000, $"bounded rendering allocated {allocated} bytes");
    }
}
