using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// Macros become comprehensions with CEL's meaning; the wrong argument shape names the shape expected (see ParseErrors).
/// The two-variable macros (cel-go's extension) bind an index and an item over a list, or a key and a value over a map.
/// </summary>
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

    [Theory]
    [InlineData("['a', 'b'].all(i, v, i < 2 && v.size() == 1)", "true : bool")]
    [InlineData("{'a': 1, 'b': 2}.exists(k, v, k == 'b' && v == 2)", "true : bool")]
    [InlineData("[5, 7].existsOne(i, v, v % 5 == i)", "true : bool")]
    [InlineData("[5, 6].existsOne(i, v, v % 5 == i)", "false : bool")]
    [InlineData("['a', 'b'].transformList(i, v, v + string(i))", "[\"a0\", \"b1\"] : list(string)")]
    [InlineData("[1, 2, 3].transformList(i, v, i != 1, v * 10)", "[10, 30] : list(int)")]
    [InlineData("{'a': 1, 'b': 2}.transformList(k, v, k + string(v))", "[\"a1\", \"b2\"] : list(string)")]
    [InlineData("{'a': 1, 'b': 2}.transformMap(k, v, v * 10)", "{\"a\": 10, \"b\": 20} : map(string, int)")]
    [InlineData("{'a': 1, 'b': 2}.transformMap(k, v, k != 'a', k)", "{\"b\": \"b\"} : map(string, string)")]
    [InlineData("[3, 4].transformMap(i, v, v)", "{0: 3, 1: 4} : map(int, int)")]
    [InlineData("dyn([1]).transformMap(i, v, v)", "{0: 1} : map(dyn, dyn)")]
    [InlineData("{'a': 0}.transformMap(k, v, 1 / v)", "error(PM0302 1 / 0 divides by zero) : map(string, int)")]
    [InlineData("[[1], [2]].all(i, xs, xs.all(j, x, x > i + j))", "true : bool")]
    public void Two_variable_macros_bind_an_index_or_key_and_an_item_or_value(string expression, string outcome)
    {
        var parsed = Parser.Parse(expression);
        var check = Checker.Check(parsed, Shape.Empty);
        Assert.True(check.Succeeded, string.Join("\n", check.Diagnostics));
        var value = Evaluation.Evaluator.Evaluate(parsed.Expression!, new Dictionary<string, Values.Value>(StringComparer.Ordinal));
        Assert.Equal(outcome, $"{value} : {check.Type}");
        Assert.Equal(parsed.Expression, Parser.Parse(Printer.Print(parsed.Expression!)).Expression);
    }

    [Theory]
    [InlineData("1.all(i, v, true)", "PM0212 all() ranges over a list or a map, but got an int")]
    [InlineData("[1].transformList(i, v, v, v)", "PM0213 transformList() needs a bool condition, but it is an int")]
    public void Two_variable_macros_are_checked(string expression, string diagnostic)
        => Assert.Equal(diagnostic, Checker.Check(Parser.Parse(expression), Shape.Empty).Diagnostics[0].ToString());

    [Fact]
    public void A_two_variable_comprehension_keeps_both_names()
    {
        var loop = Assert.IsType<ComprehensionExpr>(Parser.Parse("m.transformMap(k, v, v + 1)").Expression);
        Assert.Equal(("k", "v"), (loop.Variable, loop.Variable2));
        Assert.Equal("(@mapInsert @result k (_+_ v 1))", Scenario.Prefix(loop.Step));
        Assert.Equal(string.Empty, Assert.IsType<ComprehensionExpr>(Parser.Parse("m.all(k, true)").Expression).Variable2);
        Assert.Equal(string.Empty, new ComprehensionExpr("k", loop.Range, "@result", loop.Initial, loop.Condition, loop.Step, loop.Result, loop.Macro, default, null!).Variable2);
        Assert.NotEqual(Parser.Parse("m.all(k, v, true)").Expression, Parser.Parse("m.all(k, w, true)").Expression);
    }

    [Fact]
    public void A_transformed_map_is_charged_for_the_entries_it_copies()
    {
        var bindings = new Dictionary<string, Values.Value>(StringComparer.Ordinal)
        {
            ["m"] = Values.Value.Map(Enumerable.Range(0, 100).Select(static i => new KeyValuePair<Values.Value, Values.Value>(Values.Value.Of((long)i), Values.Value.Of((long)i)))),
        };
        var loop = Parser.Parse("m.transformMap(k, v, v)").Expression!;
        Assert.Equal(100, ((Values.MapValue)Evaluation.Evaluator.Evaluate(loop, bindings)).Count);
        Assert.Equal("PM0318", Assert.IsType<Values.ErrorValue>(Evaluation.Evaluator.Evaluate(loop, bindings, 3000)).Code);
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
