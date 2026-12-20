using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Macros become comprehensions with CEL's meaning; the wrong argument shape names the shape expected (see ParseErrors).</summary>
public sealed class Macros
{
    [Theory]
    [InlineData("[1, 2, 3].all(x, x > 0)", "true")]
    [InlineData("[1, 2, 3].all(x, x > 1)", "false")]
    [InlineData("[].all(x, x > 0)", "true")]
    [InlineData("[1, 2, 3].exists(x, x == 2)", "true")]
    [InlineData("[].exists(x, x == 2)", "false")]
    [InlineData("[1, 2, 3].exists_one(x, x > 2)", "true")]
    [InlineData("[1, 2, 3].exists_one(x, x > 1)", "false")]
    [InlineData("[1, 2, 3].map(x, x * 2)", "[2, 4, 6]")]
    [InlineData("[1, 2, 3].map(x, x > 1, x * 10)", "[20, 30]")]
    [InlineData("[1, 2, 3].filter(x, x != 2)", "[1, 3]")]
    [InlineData("{'a': 1, 'b': 2}.map(k, k)", "[\"a\", \"b\"]")]
    [InlineData("{'a': 1, 'b': 2}.all(k, k.size() == 1)", "true")]
    [InlineData("[[1], [2, 3]].map(xs, xs.map(x, x + 1))", "[[2], [3, 4]]")]
    [InlineData("[1, 2].map(x, [1, 2].map(x, x * 10))", "[[10, 20], [10, 20]]")]
    public void Expands_to_a_comprehension_with_cels_meaning(string expression, string value) => Scenario.Holds(expression, value);

    [Theory]
    [InlineData("[0, 1].all(x, 1 / x > 1)", "false")]
    [InlineData("[1, 0].all(x, 1 / x > 1)", "false")]
    [InlineData("[1, 0].exists(x, 1 / x > 0)", "true")]
    [InlineData("[0, 1].exists(x, 1 / x > 0)", "true")]
    [InlineData("[1, 0].all(x, 1 / x > 0 || true)", "true")]
    public void All_and_exists_absorb_errors_like_and_and_or(string expression, string value) => Scenario.Holds(expression, value);

    [Theory]
    [InlineData("[0, 1].exists_one(x, 1 / x > 0)", "PM0302")]
    [InlineData("[0, 1].map(x, 1 / x)", "PM0302")]
    [InlineData("[1, 0].all(x, 1 / x > 0)", "PM0302")]
    [InlineData("[0, 1].exists(x, 1 / x > 1)", "PM0302")]
    public void Other_macros_pass_errors_through(string expression, string code)
        => Assert.Equal(code, Assert.IsType<Values.ErrorValue>(Scenario.Runs(expression)).Code);

    [Theory]
    [InlineData("[0, 1].exists_one(x, 1 / x + 2 / (1 - x) > 0)")]
    [InlineData("[0, 1].filter(x, 1 / x + 2 / (1 - x) > 0)")]
    [InlineData("[0, 1].map(x, 1 / x + 2 / (1 - x) > 0, x)")]
    [InlineData("[0, 1].map(x, 1 / x + 2 / (1 - x))")]
    public void Non_absorbing_macros_keep_the_first_predicate_error(string expression)
        => Assert.Equal("error(PM0302 1 / 0 divides by zero)", Scenario.Runs(expression).ToString());

    [Fact]
    public void A_comprehension_keeps_the_macro_it_came_from()
    {
        var loop = Assert.IsType<ComprehensionExpr>(Parser.Parse("xs.all(x, x > 0)").Expression);
        Assert.Equal("x", loop.Variable);
        Assert.Equal("@result", loop.Accumulator);
        Assert.Equal("xs.all(x, x > 0)", loop.Macro.ToString());
        Assert.Equal("(_&&_ @result (_>_ x 0))", Scenario.Prefix(loop.Step));
        Assert.Equal("(@not_strictly_false @result)", Scenario.Prefix(loop.Condition));
        Assert.Equal("true", Scenario.Prefix(loop.Initial));
        Assert.Equal("@result", Scenario.Prefix(loop.Result));
    }

    [Fact]
    public void Has_becomes_a_presence_test()
    {
        var select = Assert.IsType<SelectExpr>(Parser.Parse("has(a.b)").Expression);
        Assert.True(select.IsTest);
        Assert.Equal("has(a.b)", select.ToString());
    }

    [Fact]
    public void A_receiver_call_of_a_macro_name_with_any_other_receiver_shape_is_still_a_macro()
        => Assert.Equal(ExprKind.Comprehension, Parser.Parse("f(x).map(y, y)").Expression!.Kind);
}
