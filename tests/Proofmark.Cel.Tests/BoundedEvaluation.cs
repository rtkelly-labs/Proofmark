using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// The public evaluator is safe for untrusted text: it gives a value or an error value, never throws, and stops a run
/// that does too much work (PM0318) or a tree built in code that nests too deep (PM0317).
/// </summary>
public sealed class BoundedEvaluation
{
    private static Value Run(string text, long limit, IReadOnlyDictionary<string, Value>? bindings = null)
        => Evaluator.Evaluate(Parser.Parse(text).Expression!, bindings ?? new Dictionary<string, Value>(), limit);

    private static Dictionary<string, Value> Items(int count) => new() { ["xs"] = Value.List(Enumerable.Range(0, count).Select(static i => Value.Of((long)i))) };

    [Fact]
    public void A_value_or_an_error_value_comes_back()
    {
        Assert.Equal("[2, 4, 6]", Evaluator.Evaluate(Parser.Parse("[1, 2, 3].map(x, x * 2)").Expression!, new Dictionary<string, Value>()).ToString());
        Assert.Equal("error(PM0302 1 / 0 divides by zero)", Evaluator.Evaluate(Parser.Parse("1 / 0").Expression!, new Dictionary<string, Value>()).ToString());
    }

    [Fact]
    public void A_step_is_a_node_or_a_loop_turn_and_a_join_costs_what_it_builds()
    {
        // 'ab' + 'cd': three nodes, then four characters built.
        Assert.Equal("\"abcd\"", Run("'ab' + 'cd'", 7).ToString());
        Assert.Equal("error(PM0318 the evaluation took more than 6 steps; it does too much work to finish)", Run("'ab' + 'cd'", 6).ToString());
        Assert.Equal("b\"abcd\"", Run("b'ab' + b'cd'", 7).ToString());
        Assert.Equal("error(PM0318 the evaluation took more than 6 steps; it does too much work to finish)", Run("b'ab' + b'cd'", 6).ToString());
        Assert.Equal("[1, 2]", Run("[1] + [2]", 7).ToString());
        Assert.Equal("error(PM0318 the evaluation took more than 6 steps; it does too much work to finish)", Run("[1] + [2]", 6).ToString());
        Assert.Equal("3", Run("1 + 2", 3).ToString());
        Assert.Equal("error(PM0318 the evaluation took more than 2 steps; it does too much work to finish)", Run("1 + 2", 2).ToString());
    }

    [Fact]
    public void Nested_loops_stop_at_the_default_limit()
    {
        var expression = Parser.Parse("xs.all(x, xs.all(y, true))").Expression!;
        Assert.Equal(1_000_000, Evaluator.DefaultStepLimit);
        Assert.Equal("true", Evaluator.Evaluate(expression, Items(100)).ToString());
        Assert.Equal(
            "error(PM0318 the evaluation took more than 1000000 steps; it does too much work to finish)",
            Evaluator.Evaluate(expression, Items(1001)).ToString());
    }

    [Fact]
    public void A_spent_run_stops_whole_so_no_operator_absorbs_it()
        => Assert.Equal(
            "error(PM0318 the evaluation took more than 1000 steps; it does too much work to finish)",
            Run("xs.all(x, xs.all(y, true)) || true", 1000, Items(100)).ToString());

    [Fact]
    public void A_loop_of_joins_is_charged_for_its_copying()
    {
        // map joins its running list once per item, so 2,000 items build about two million elements; all builds none.
        Assert.Equal("true", Evaluator.Evaluate(Parser.Parse("xs.all(x, x >= 0)").Expression!, Items(2000)).ToString());
        Assert.Equal(
            "error(PM0318 the evaluation took more than 1000000 steps; it does too much work to finish)",
            Evaluator.Evaluate(Parser.Parse("size(xs.map(x, x)) > 0").Expression!, Items(2000)).ToString());
    }

    [Fact]
    public void A_tree_built_in_code_deeper_than_the_parser_allows_is_refused_before_it_runs()
    {
        Expr deep = new ConstantExpr(Value.Of(1L));
        for (var i = 0; i < SyntaxErrors.DepthLimit; i++)
        {
            deep = new CallExpr(null, Operators.Negate, [deep]);
        }

        Assert.Equal("error(PM0317 the expression nests more than 250 levels deep)", Evaluator.Evaluate(deep, new Dictionary<string, Value>()).ToString());
        Assert.Equal("-1", Evaluator.Evaluate(((CallExpr)deep).Arguments[0], new Dictionary<string, Value>()).ToString());
    }

    [Fact]
    public void Missing_bindings_mean_no_names_have_values()
        => Assert.Equal("error(PM0312 'x' has no value)", Evaluator.Evaluate(Parser.Parse("x").Expression!, null!).ToString());
}
