using Proofmark.Values;
using Xunit;

namespace Proofmark.Regression.Tests.Surface;

/// <summary>
/// The values API as a host calls it: each typed value held as its own type, and each operation called directly rather
/// than through an expression. The expression suites reach these only through the evaluator, so the public API gate
/// found them unbound.
/// </summary>
public sealed class ValueSurface
{
    [Fact]
    public void Each_typed_value_reports_its_kind_and_payload_and_equals_its_factory_twin()
    {
        BoolValue truth = new(true);
        IntValue integer = new(-7);
        UintValue unsigned = new(7);
        DoubleValue real = new(2.5);
        StringValue text = new("tea");
        ErrorValue error = new("no_such_field", "no field 'x'");
        var bytes = (BytesValue)Value.OfBytes([1, 2]);
        var list = (ListValue)Value.List(Value.Of(1L));
        var map = (MapValue)Value.Map([new(Value.Of("a"), Value.Of(1L))]);

        Assert.Equal(
            "Bool true, Int -7, Uint 7, Double 2.5, String tea, Error no_such_field: no field 'x', Bytes 2, List 1, Map 1",
            $"{truth.Kind} {(truth.Truth ? "true" : "false")}, {integer.Kind} {integer.Number}, {unsigned.Kind} {unsigned.Number}"
                + $", {real.Kind} {real.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {text.Kind} {text.Text}"
                + $", {error.Kind} {error.Code}: {error.Message}, {bytes.Kind} {bytes.Bytes.Count}, {list.Kind} {list.Items.Count}, {map.Kind} {map.Count}");

        Assert.True(truth.Equals(Value.True) && truth.GetHashCode() == Value.True.GetHashCode());
        Assert.True(integer.Equals(Value.Of(-7L)) && integer.GetHashCode() == Value.Of(-7L).GetHashCode());
        Assert.True(unsigned.Equals(Value.Of(7UL)) && unsigned.GetHashCode() == Value.Of(7UL).GetHashCode());
        Assert.True(real.Equals(Value.Of(2.5)) && real.GetHashCode() == Value.Of(2.5).GetHashCode());
        Assert.True(text.Equals(Value.Of("tea")) && text.GetHashCode() == Value.Of("tea").GetHashCode());
        Assert.True(error.Equals(Value.Error("no_such_field", "no field 'x'")) && error.GetHashCode() == Value.Error("no_such_field", "no field 'x'").GetHashCode());
        Assert.True(bytes.Equals(Value.OfBytes([1, 2])) && bytes.GetHashCode() == Value.OfBytes([1, 2]).GetHashCode());
        Assert.True(list.Equals(Value.List(Value.Of(1L))) && list.GetHashCode() == Value.List(Value.Of(1L)).GetHashCode());
        Assert.True(map.Equals(Value.Map([new(Value.Of("a"), Value.Of(1L))])) && map.GetHashCode() == Value.Map([new(Value.Of("a"), Value.Of(1L))]).GetHashCode());
    }

    [Fact]
    public void A_typed_value_is_not_equal_to_one_of_another_kind_or_payload()
    {
        Assert.False(new IntValue(1).Equals(Value.Of(1UL)));
        Assert.False(new IntValue(1).Equals(new IntValue(2)));
        Assert.False(new UintValue(1).Equals(Value.Of(1L)));
        Assert.False(new DoubleValue(1).Equals(Value.Of(1L)));
        Assert.False(new BoolValue(true).Equals(Value.False));
        Assert.False(new StringValue("a").Equals(Value.Of("b")));
        Assert.False(new ErrorValue("a", "m").Equals(Value.Error("b", "m")));
        Assert.False(((BytesValue)Value.OfBytes([1])).Equals(Value.OfBytes([2])));
        Assert.False(((ListValue)Value.List(Value.Of(1L))).Equals(Value.List(Value.Of(2L))));
        Assert.False(((MapValue)Value.Map([new(Value.Of("a"), Value.Of(1L))])).Equals(Value.Map([new(Value.Of("a"), Value.Of(2L))])));
    }

    public static TheoryData<string, Func<Value>, string> Operations => new()
    {
        { "1 + 2", static () => ValueOperations.Add(Value.Of(1L), Value.Of(2L)), "3" },
        { "5 - 7", static () => ValueOperations.Subtract(Value.Of(5L), Value.Of(7L)), "-2" },
        { "3 * 4", static () => ValueOperations.Multiply(Value.Of(3L), Value.Of(4L)), "12" },
        { "7 / 2", static () => ValueOperations.Divide(Value.Of(7L), Value.Of(2L)), "3" },
        { "7 % 2", static () => ValueOperations.Remainder(Value.Of(7L), Value.Of(2L)), "1" },
        { "-(5)", static () => ValueOperations.Negate(Value.Of(5L)), "-5" },
        { "!true", static () => ValueOperations.Not(Value.True), "false" },
        { "true && false", static () => ValueOperations.And(Value.True, Value.False), "false" },
        { "false || true", static () => ValueOperations.Or(Value.False, Value.True), "true" },
        { "true ? 1 : 2", static () => ValueOperations.Conditional(Value.True, static () => Value.Of(1L), static () => Value.Of(2L)), "1" },
        { "1 == 1.0", static () => ValueOperations.Equal(Value.Of(1L), Value.Of(1.0)), "true" },
        { "1 != 2", static () => ValueOperations.NotEqual(Value.Of(1L), Value.Of(2L)), "true" },
        { "1 < 2", static () => ValueOperations.Less(Value.Of(1L), Value.Of(2L)), "true" },
        { "2 <= 2", static () => ValueOperations.LessOrEqual(Value.Of(2L), Value.Of(2L)), "true" },
        { "1 > 2", static () => ValueOperations.Greater(Value.Of(1L), Value.Of(2L)), "false" },
        { "1 >= 2", static () => ValueOperations.GreaterOrEqual(Value.Of(1L), Value.Of(2L)), "false" },
        { "2 in [1, 2]", static () => ValueOperations.In(Value.Of(2L), Value.List(Value.Of(1L), Value.Of(2L))), "true" },
        { "[10, 20][1]", static () => ValueOperations.Index(Value.List(Value.Of(10L), Value.Of(20L)), Value.Of(1L)), "20" },
        { "{'a': 1}.a", static () => ValueOperations.Select(Value.Map([new(Value.Of("a"), Value.Of(1L))]), "a"), "1" },
        { "has({'a': 1}.b)", static () => ValueOperations.Has(Value.Map([new(Value.Of("a"), Value.Of(1L))]), "b"), "false" },
        { "size('tea')", static () => ValueOperations.Size(Value.Of("tea")), "3" },
        { "'tea'.contains('e')", static () => ValueOperations.Contains(Value.Of("tea"), Value.Of("e")), "true" },
        { "'tea'.startsWith('t')", static () => ValueOperations.StartsWith(Value.Of("tea"), Value.Of("t")), "true" },
        { "'tea'.endsWith('t')", static () => ValueOperations.EndsWith(Value.Of("tea"), Value.Of("t")), "false" },
        { "'tea'.matches('^t.a$')", static () => ValueOperations.Matches(Value.Of("tea"), Value.Of("^t.a$")), "true" },
        { "bool('true')", static () => ValueOperations.ToBool(Value.Of("true")), "true" },
        { "bytes('hi')", static () => ValueOperations.ToBytes(Value.Of("hi")), "b\"hi\"" },
        { "double(2)", static () => ValueOperations.ToDouble(Value.Of(2L)), "2.0" },
        { "int(2.9)", static () => ValueOperations.ToInt(Value.Of(2.9)), "2" },
        { "uint(3)", static () => ValueOperations.ToUint(Value.Of(3L)), "3u" },
        { "string(3u)", static () => ValueOperations.ToText(Value.Of(3UL)), "\"3\"" },
        { "[1, 2].all(x, x > 0)", static () => ValueOperations.All(Value.List(Value.Of(1L), Value.Of(2L)), static x => ValueOperations.Greater(x, Value.Of(0L))), "true" },
        { "[1, 2].exists(x, x > 1)", static () => ValueOperations.Exists(Value.List(Value.Of(1L), Value.Of(2L)), static x => ValueOperations.Greater(x, Value.Of(1L))), "true" },
        { "[1, 2].exists_one(x, x > 0)", static () => ValueOperations.ExistsOne(Value.List(Value.Of(1L), Value.Of(2L)), static x => ValueOperations.Greater(x, Value.Of(0L))), "false" },
        { "[1, 2].filter(x, x > 1)", static () => ValueOperations.Filter(Value.List(Value.Of(1L), Value.Of(2L)), static x => ValueOperations.Greater(x, Value.Of(1L))), "[2]" },
        { "[1, 2].map(x, x * 2)", static () => ValueOperations.Map(Value.List(Value.Of(1L), Value.Of(2L)), static x => ValueOperations.Multiply(x, Value.Of(2L))), "[2, 4]" },
        { "[1, 2].map(x, x > 1, x * 2)", static () => ValueOperations.Map(Value.List(Value.Of(1L), Value.Of(2L)), static x => ValueOperations.Greater(x, Value.Of(1L)), static x => ValueOperations.Multiply(x, Value.Of(2L))), "[4]" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void Each_operation_called_directly_gives_what_the_expression_gives(string expression, Func<Value> operation, string expected) =>
        Assert.Equal((expression, expected), (expression, operation().ToString()));
}
