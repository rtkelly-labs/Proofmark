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
        Assert.Equal("error(PM0302 1 / 0 divides by zero)", Evaluator.Evaluate(Parser.Parse("[1].map(x, 1 / 0)").Expression!, new Dictionary<string, Value>()).ToString());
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
    public void Collection_visits_spend_steps_for_the_collection_weight()
    {
        var bindings = Items(100_000);
        Assert.Equal("PM0318", Assert.IsType<ErrorValue>(Run("0 in xs", 4, bindings)).Code);
        Assert.Equal(Value.True, Run("0 in xs", 200_005, bindings));
        Assert.Equal("PM0318", Assert.IsType<ErrorValue>(Run("xs != xs || true", 10, bindings)).Code);
        Assert.Equal(Value.True, Run("xs == xs", 200_005, bindings));
        bindings["m"] = Value.Map([new(Value.Of("k"), Value.List(Value.True))]);
        Assert.Equal("PM0318", Assert.IsType<ErrorValue>(Run("m == m", 5, bindings)).Code);
        Assert.Equal(Value.True, Run("m == m", 7, bindings));
    }

    [Fact]
    public void Short_circuiting_leaves_the_unused_operand_unspent()
    {
        Assert.Equal(Value.True, Run("true || false", 2));
        Assert.Equal(Value.False, Run("false && true", 2));
    }

    [Fact]
    public void Deep_bindings_stop_at_the_depth_limit_instead_of_the_call_stack()
    {
        Value left = Value.Of(1L);
        Value right = Value.Of(1UL);
        for (var i = 0; i <= SyntaxErrors.DepthLimit; i++)
        {
            left = Value.List(left);
            right = Value.List(right);
        }

        Assert.Equal("PM0317", Assert.IsType<ErrorValue>(left).Code);
        Assert.Equal("PM0317", Assert.IsType<ErrorValue>(right).Code);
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

    // [[0]].map(a, [a, a]).map(a, [a, a])…: each level costs a few steps and holds its item twice, so the value doubles.
    private static string Doubled(int levels) => "[[0]]" + string.Concat(Enumerable.Repeat(".map(a, [a, a])", levels));

    private static Dictionary<string, Value> Text(int length) => new() { ["s"] = Value.Of(new string('a', length)) };

    private const string Spent1000 = "error(PM0318 the evaluation took more than 1000 steps; it does too much work to finish)";

    [Fact]
    public void A_value_that_shares_its_items_may_hold_no_more_than_the_step_limit()
    {
        // Security finding EV-1: 24 levels held 2^24 items for 150 steps, and comparing two of them took seconds,
        // doubling with every level, all within a 1,000-step limit.
        Assert.Equal("true", Run($"{Doubled(3)} == {Doubled(3)}", 1000).ToString());
        Assert.Equal("[[[[0], [0]], [[0], [0]]]]", Run(Doubled(2), 1000).ToString());
        Assert.Equal(Spent1000, Run(Doubled(24), 1000).ToString());
        Assert.Equal(Spent1000, Run($"{Doubled(24)} == {Doubled(24)}", 1000).ToString());
        // Eight levels hold 768 items, within the limit; two of them in one map or list do not fit.
        Assert.Equal("true", Run($"size({Doubled(8)}) == 1", 1000).ToString());
        Assert.Equal(Spent1000, Run("{'a': " + Doubled(8) + ", 'b': " + Doubled(8) + "}", 1000).ToString());
        Assert.Equal(Spent1000, Run(Doubled(8) + " + " + Doubled(8), 1000).ToString());
        Assert.Equal(Spent1000, Run("[1, 2].transformMap(i, v, " + Doubled(8) + ")", 1000).ToString());
    }

    [Fact]
    public void Comparing_or_searching_a_value_costs_a_step_for_each_item_it_may_visit()
    {
        // Security finding EV-2: these were one step each, so a loop over a large bound value ran quadratic unbounded.
        Assert.Equal("true", Run("xs == xs && 1 in xs && !(xs != xs)", 1000, Items(200)).ToString());
        Assert.Equal(Spent1000, Run("xs == xs", 1000, Items(1000)).ToString());
        Assert.Equal(Spent1000, Run("xs != xs", 1000, Items(1000)).ToString());
        Assert.Equal(Spent1000, Run("1 in xs", 1000, Items(1000)).ToString());
        Assert.Equal("true", Run("'a' in {'a': 1}", 1000).ToString());
        Assert.Equal("true", Run("s.contains('a') && s.startsWith('a') && s.endsWith('a') && s.matches('a')", 1000, Text(200)).ToString());
        Assert.Equal(Spent1000, Run("s.contains('b')", 1000, Text(1000)).ToString());
        Assert.Equal(Spent1000, Run("s.startsWith('b')", 1000, Text(1000)).ToString());
        Assert.Equal(Spent1000, Run("s.endsWith('b')", 1000, Text(1000)).ToString());
        Assert.Equal(Spent1000, Run("s.matches('b')", 1000, Text(1000)).ToString());
        Assert.Equal(Spent1000, Run("matches(s, 'b')", 1000, Text(1000)).ToString());
    }

    [Theory]
    // Security findings EV-2 and EV-4: each of these read a whole operand for one step, so a loop over a large bound
    // string ran unbounded; an error quoting it wrote all of it before cutting the quote to 60 characters.
    [InlineData("size(s) >= 0")]
    [InlineData("s.size() >= 0")]
    [InlineData("s < s")]
    [InlineData("int(s) == 1")]
    [InlineData("timestamp(s) == timestamp(s)")]
    [InlineData("size(bytes(s)) > 0")]
    [InlineData("s in {'k': 1}")]
    [InlineData("{'k': 1}[s] == 1")]
    [InlineData("{}[s] == 1")]
    [InlineData("{'k': 1}[?s].hasValue()")]
    public void Every_function_pays_for_each_character_and_item_it_is_given(string expression)
    {
        Assert.Equal(Spent1000, Run(expression, 1000, Text(1000)).ToString());
        Assert.NotEqual(Spent1000, Run(expression, 1000, Text(100)).ToString());
    }

    [Theory]
    // These read a fixed part of what they are given, so a large value costs them nothing more.
    [InlineData("size(xs) == 1000", "true")]
    [InlineData("xs.size() == 1000", "true")]
    [InlineData("{'a': 1}.size() == 1 && size({'a': 1}) == 1", "true")]
    [InlineData("xs[999]", "999")]
    [InlineData("xs[?0].value()", "0")]
    [InlineData("type(dyn(xs)) == list", "true")]
    [InlineData("optional.of(xs).hasValue() && optional.ofNonZeroValue(xs).hasValue()", "true")]
    [InlineData("{'a': 1}.?a.value()", "1")]
    public void Reading_a_fixed_part_of_a_value_costs_nothing_more(string expression, string value) =>
        Assert.Equal(value, Run(expression, 1000, new Dictionary<string, Value>(Items(1000)) { ["s"] = Value.Of("") }).ToString());

    [Fact]
    public void A_value_nested_deeper_than_an_expression_may_nest_is_PM0317()
    {
        // Security finding EV-6: comparing or writing a bound value 100,000 levels deep overflowed the stack, which
        // ends the process; no error value can catch it.
        var deep = Value.Of(1L);
        for (var i = 1; i < SyntaxErrors.DepthLimit; i++)
        {
            deep = Value.List(deep);
        }

        Assert.Equal("true", Run("x == x", 1000, new Dictionary<string, Value> { ["x"] = deep }).ToString());
        Assert.Equal("error(PM0317 the value nests more than 250 levels deep)", Value.List(deep).ToString());
        Assert.Equal("error(PM0317 the value nests more than 250 levels deep)", Value.Map([new(Value.Of("k"), deep)]).ToString());
        Assert.Equal("error(PM0317 the value nests more than 250 levels deep)", Value.OptionalOf(deep).ToString());
        Assert.Equal("error(PM0317 the value nests more than 250 levels deep)", Run("[x]", 1000, new Dictionary<string, Value> { ["x"] = deep }).ToString());
        var mapBindings = new Dictionary<string, Value> { ["ys"] = Value.List(Value.Of(1L)), ["x"] = deep };
        Assert.Equal("error(PM0317 the value nests more than 250 levels deep)", Run("ys.map(y, x)", 1000, mapBindings).ToString());
    }

    [Fact]
    public void A_weight_too_large_to_count_saturates_and_is_still_refused()
    {
        var shared = Value.List(Value.Of(1L));
        for (var i = 0; i < 70; i++)
        {
            shared = Value.List(shared, shared);
        }

        var bound = new Dictionary<string, Value> { ["x"] = shared, ["m"] = Value.Map([new(Value.Of("a"), shared), new(Value.Of("b"), shared)]) };
        Assert.Equal(
            "error(PM0318 the evaluation took more than 1000000 steps; it does too much work to finish)",
            Evaluator.Evaluate(Parser.Parse("x == x").Expression!, bound).ToString());
        Assert.Equal(
            "error(PM0318 the evaluation took more than 1000000 steps; it does too much work to finish)",
            Evaluator.Evaluate(Parser.Parse("m == m").Expression!, bound).ToString());
        Assert.Equal(
            "error(PM0318 the evaluation took more than 1000000 steps; it does too much work to finish)",
            Evaluator.Evaluate(Parser.Parse("optional.of(x) == optional.of(x)").Expression!, bound).ToString());
    }

    [Fact]
    public void All_of_a_runs_patterns_share_one_time_limit_and_using_it_up_stops_the_run()
    {
        // Security finding EV-3: each matches had a second of its own, so a loop of slow patterns ran one second a turn.
        var empty = new Dictionary<string, Value>();
        Assert.Equal("true", Evaluator.Evaluate(Parser.Parse("'tea'.matches('^t.a$')").Expression!, empty, 1000, "", TimeSpan.FromSeconds(10)).ToString());
        Assert.Equal(
            "error(PM0311 matches() gave up on \"b\": it took longer than a second)",
            Evaluator.Evaluate(Parser.Parse("s.matches('b') || true").Expression!, Text(100_000), 1_000_000, "", TimeSpan.FromTicks(1)).ToString());
        Assert.Equal(
            "error(PM0311 matches() gave up on \"^(a+)+$\": it took longer than a second)",
            Evaluator.Evaluate(Parser.Parse("[1, 2, 3].exists(i, s.matches('^(a+)+$')) || true").Expression!, Text(10_000_000), 100_000_000, "", TimeSpan.FromTicks(1)).ToString());
        Assert.Equal("error(PM0305 matches() needs two strings, but got an int)", Run("'a'.matches(1)", 1000).ToString());
    }

    [Fact]
    public void Missing_bindings_mean_no_names_have_values()
        => Assert.Equal("error(PM0312 'x' has no value)", Evaluator.Evaluate(Parser.Parse("x").Expression!, null!).ToString());
}
