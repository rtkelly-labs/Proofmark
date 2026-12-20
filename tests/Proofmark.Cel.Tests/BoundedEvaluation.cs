using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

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
    public void A_rejected_join_does_not_allocate_the_result()
    {
        var bindings = new Dictionary<string, Value> { ["s"] = Value.Of(new string('a', 1_000_000)) };
        var tree = Parser.Parse("s + s").Expression!;
        _ = Evaluator.Evaluate(tree, bindings, 3);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = Evaluator.Evaluate(tree, bindings, 3);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal("PM0318", Assert.IsType<ErrorValue>(result).Code);
        Assert.True(allocated < 100_000, $"Rejected join allocated {allocated} bytes");
    }

    [Fact]
    public void Collection_visits_spend_steps_and_stop_at_the_first_match()
    {
        var bindings = Items(100_000);
        Assert.Equal(Value.True, Run("0 in xs", 4, bindings));
        Assert.Equal("PM0318", Assert.IsType<ErrorValue>(Run("-1 in xs", 4, bindings)).Code);
        Assert.Equal("PM0318", Assert.IsType<ErrorValue>(Run("xs != xs || true", 10, bindings)).Code);
        Assert.Equal(Value.True, Run("xs == xs", 100_003, bindings));
        bindings["m"] = Value.Map([new(Value.Of("k"), Value.List(Value.True))]);
        Assert.Equal("PM0318", Assert.IsType<ErrorValue>(Run("m == m", 4, bindings)).Code);
        Assert.Equal(Value.True, Run("m == m", 5, bindings));
    }

    [Fact]
    public void Short_circuiting_leaves_the_unused_operand_unspent()
    {
        Assert.Equal(Value.True, Run("true || false", 2));
        Assert.Equal(Value.False, Run("false && true", 2));
    }

    [Fact]
    public void Deep_bindings_use_the_step_budget_instead_of_the_call_stack()
    {
        Value left = Value.Of(1L);
        Value right = Value.Of(1UL);
        for (var i = 0; i < 20_000; i++)
        {
            left = Value.List(left);
            right = Value.List(right);
        }

        var bindings = new Dictionary<string, Value> { ["a"] = left, ["b"] = right };
        Assert.Equal("PM0318", Assert.IsType<ErrorValue>(Run("a == b", 20_002, bindings)).Code);
        Assert.Equal(Value.True, Run("a == b", 20_003, bindings));
        Assert.False(left.Equals(right));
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
