using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Select, index and receiver calls chain left to right; reserved words can be fields and receiver calls, not names.</summary>
public sealed class Selectors
{
    [Theory]
    [InlineData("a.b.c", "(. (. a b) c)")]
    [InlineData("a.b(1).c", "(. (a.b 1) c)")]
    [InlineData("a[0][1]", "(_[_] (_[_] a 0) 1)")]
    [InlineData("a.b[0].c(d)[e]", "(_[_] ((_[_] (. a b) 0).c d) e)")]
    [InlineData("f(a, b).g()", "((f a b).g)")]
    [InlineData("a.if", "(. a if)")]
    [InlineData("a.as()", "(a.as)")]
    [InlineData("a.for(1)", "(a.for 1)")]
    [InlineData("has(a.b.c)", "(has (. a b) c)")]
    [InlineData("[1, 2,]", "[1 2]")]
    [InlineData("{'a': 1, 'b': 2,}", "{\"a\":1 \"b\":2}")]
    [InlineData("f()", "(f)")]
    [InlineData("f(1,)", "(f 1)")]
    public void Chains_left_to_right(string expression, string tree) => Assert.Equal(tree, Scenario.Tree(expression));

    [Theory]
    [InlineData("{'a': {'b': 2}}.a.b", "2")]
    [InlineData("{'a': [1, 2]}.a[1]", "2")]
    [InlineData("[[1, 2], [3]][0][1]", "2")]
    [InlineData("{'as': 1}.as", "1")]
    [InlineData("{1: 'x'}[1]", "\"x\"")]
    [InlineData("has({'a': 1}.a)", "true")]
    [InlineData("has({'a': 1}.b)", "false")]
    [InlineData("'tea'.size()", "3")]
    [InlineData("size('tea')", "3")]
    public void Selects_by_name_and_position(string expression, string value) => Scenario.Holds(expression, value);

    [Fact]
    public void Names_resolve_against_the_shape_and_the_bindings()
    {
        var shape = Shape.Empty.WithVariable("order", ExprType.MapOf(ExprType.String, ExprType.Int));
        var order = Value.Map([new(Value.Of("total"), Value.Of(120L))]);
        Scenario.Holds("order.total > 100", "true", shape, new Dictionary<string, Value> { ["order"] = order });
    }
}
