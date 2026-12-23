using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// <c>map</c> and <c>filter</c> join their running list once per item. The join is charged for every element it builds,
/// so the step count stays quadratic and PM0318 trips at the same inputs as ever; the list itself is built once, so
/// what a run allocates grows with the items, not with their square.
/// </summary>
public sealed class LinearMacros
{
    private static Dictionary<string, Value> Items(int count) =>
        new(StringComparer.Ordinal) { ["xs"] = Value.List(Enumerable.Range(0, count).Select(static i => Value.Of((long)i))) };

    /// <summary>The fewest steps each macro needs over 512 and 1,024 items: the logical charges, pinned.</summary>
    public static TheoryData<string, int, long> Charges() => new()
    {
        { "xs.map(x, x)", 512, 134_404 },
        { "xs.map(x, x)", 1024, 530_948 },
        { "xs.filter(x, true)", 512, 135_428 },
        { "xs.filter(x, true)", 1024, 532_996 },
        { "xs.map(x, x % 2 == 0, x)", 1024, 142_084 },
        { "xs.transformList(i, x, x)", 1024, 530_948 },
        { "xs.all(x, true)", 1024, 6_148 },
        { "xs.transformMap(i, x, x)", 512, 134_404 },
        { "xs.transformMap(i, x, x)", 1024, 530_948 },
        { "xs.transformMap(i, x, x % 2 == 0, x)", 1024, 142_084 },
    };

    [Theory]
    [MemberData(nameof(Charges))]
    public void A_macro_spends_the_steps_it_always_has(string text, int count, long steps)
    {
        var expression = Parser.Parse(text).Expression!;
        var items = Items(count);

        Assert.Equal(steps, Fewest(expression, items));
    }

    [Theory]
    [InlineData("xs.map(x, x)", 430_000)]
    [InlineData("xs.filter(x, true)", 520_000)]
    [InlineData("xs.transformMap(i, x, x)", 226_000)]
    public void Past_the_default_limit_a_macro_still_stops_and_allocates_as_it_goes(string text, long budget)
    {
        var expression = Parser.Parse(text).Expression!;
        var (small, large, past) = (Items(512), Items(1024), Items(1500));
        _ = Evaluator.Evaluate(expression, small);

        var at512 = Bytes(() => Evaluator.Evaluate(expression, small));
        var at1024 = Bytes(() => Evaluator.Evaluate(expression, large));
        var at1500 = Bytes(() => Evaluator.Evaluate(expression, past));

        Assert.Equal(
            "error(PM0318 the evaluation took more than 1000000 steps; it does too much work to finish)",
            Evaluator.Evaluate(expression, past).ToString());
        Assert.Equal("1024", Evaluator.Evaluate(new CallExpr(null, "size", [expression]), large).ToString());
        // Measured over 512 items: map 357 KB, filter 431 KB (1.45 MB and 1.53 MB when each join copied its running list,
        // and four times that over 1,024 items); budgets are about a fifth over. Twice the items cost about twice the bytes.
        Assert.True(at512 <= budget, $"{text} over 512 items allocated {at512:N0} bytes; its budget is {budget:N0}");
        Assert.True(at1024 <= 2.2 * at512, $"{text}: 1,024 items allocated {at1024:N0} bytes, 512 items {at512:N0}");
        Assert.True(at1500 <= 3.3 * at512, $"{text}: 1,500 items allocated {at1500:N0} bytes before stopping, 512 items {at512:N0}");
    }

    [Fact]
    public void Lists_that_share_a_buffer_keep_their_own_items()
    {
        // Built in code, so the running list can be read, joined twice, and joined onto itself.
        var acc = new IdentifierExpr("@result");
        var x = new IdentifierExpr("x");
        Expr Join(Expr left, Expr right) => new CallExpr(null, Operators.Add, [left, right]);
        ComprehensionExpr Loop(Expr initial, Expr step) =>
            new("x", new IdentifierExpr("xs"), "@result", initial, new ConstantExpr(Value.True), step, acc, new CallExpr(null, "map", []), default, string.Empty);
        var items = Items(3);

        Assert.Equal("[[], [[]], [[], [[]]]]", Evaluator.Evaluate(Loop(new ListExpr([]), Join(acc, new ListExpr([acc]))), items).ToString());
        Assert.Equal("[2, 1, 0]", Evaluator.Evaluate(Loop(new ListExpr([]), Join(new ListExpr([x]), acc)), items).ToString());
        Assert.Equal("[9, 0, 1, 2]", Evaluator.Evaluate(Loop(new ListExpr([new ConstantExpr(Value.Of(9L))]), Join(acc, new ListExpr([x]))), items).ToString());
        Assert.Equal("[0, 0, 1, 0, 0, 1, 2]", Evaluator.Evaluate(Loop(new ListExpr([]), Join(Join(acc, acc), new ListExpr([x]))), items).ToString());
        // The second join reads the running list after the first has appended to its buffer, so it copies.
        Assert.Equal(
            "[0, 0, 1, 0, 0, 1, 2, 0, 0, 1, 0, 0, 1, 2]",
            Evaluator.Evaluate(Loop(new ListExpr([]), Join(Join(acc, new ListExpr([x])), Join(acc, new ListExpr([x])))), items).ToString());
        Assert.Equal("error(PM0302 0 / 0 divides by zero)", Evaluator.Evaluate(Loop(new ListExpr([]), Join(acc, new ListExpr([new CallExpr(null, Operators.Divide, [x, new ConstantExpr(Value.Of(0L))])]))), items).ToString());
    }

    [Fact]
    public void Maps_that_share_a_buffer_keep_their_own_entries()
    {
        // Built in code: transformMap's insert, on maps the loop did not build or onto which it inserts twice.
        var acc = new IdentifierExpr("@result");
        var x = new IdentifierExpr("x");
        Expr Insert(Expr map, Expr key, Expr value) => new CallExpr(null, Parser.MapInsert, [map, key, value]);
        Expr Lit(long n) => new ConstantExpr(Value.Of(n));
        ComprehensionExpr Loop(Expr initial, Expr step) =>
            new("x", new IdentifierExpr("xs"), "@result", initial, new ConstantExpr(Value.True), step, acc, new CallExpr(null, "transformMap", []), default, string.Empty);
        var items = Items(3);
        Value Run(Expr initial, Expr step) => Evaluator.Evaluate(Loop(initial, step), items);

        Assert.Equal("{9: 9, 0: 0, 1: 1, 2: 2}", Run(new MapExpr([new(Lit(9), Lit(9))]), Insert(acc, x, x)).ToString());
        // The inner insert appends key x to the running map's buffer; the running map still lacks it, and the outer
        // insert of the same key, no longer onto the whole buffer, copies.
        var twice = Insert(acc, x, new ListExpr([new CallExpr(null, "size", [Insert(acc, x, x)]), new CallExpr(null, Operators.In, [x, acc])]));
        Assert.Equal("{0: [1, false], 1: [2, false], 2: [3, false]}", Run(new MapExpr([]), twice).ToString());
        Assert.Equal("{0: [{}], 1: [{0: [{}]}], 2: [{0: [{}], 1: [{0: [{}]}]}]}", Run(new MapExpr([]), Insert(acc, x, new ListExpr([acc]))).ToString());
        Assert.Equal("error(PM0302 1 / 0 divides by zero)", Run(new MapExpr([]), Insert(acc, new CallExpr(null, Operators.Divide, [Lit(1), Lit(0)]), x)).ToString());
        Assert.Equal("error(PM0302 1 / 0 divides by zero)", Run(new MapExpr([]), Insert(acc, x, new CallExpr(null, Operators.Divide, [Lit(1), Lit(0)]))).ToString());
        Assert.Equal("error(PM0309 a double can't be a map key; keys are ints, uints, bools or strings)", Run(new MapExpr([]), Insert(acc, new ConstantExpr(Value.Of(1.5)), x)).ToString());
        Assert.Equal("error(PM0308 the map repeats the key 7)", Run(new MapExpr([]), Insert(acc, Lit(7), x)).ToString());
    }

    [Fact]
    public void A_map_one_run_built_is_copied_by_the_next_run_that_inserts_into_it()
    {
        var built = Evaluator.Evaluate(Parser.Parse("xs.transformMap(i, x, x)").Expression!, Items(2));
        var acc = new IdentifierExpr("@result");
        var insert = new ComprehensionExpr(
            "x", new IdentifierExpr("xs"), "@result", new IdentifierExpr("m"), new ConstantExpr(Value.True),
            new CallExpr(null, Parser.MapInsert, [acc, new CallExpr(null, Operators.Add, [new IdentifierExpr("x"), new ConstantExpr(Value.Of(5L))]), new IdentifierExpr("x")]),
            acc, new CallExpr(null, "transformMap", []), default, string.Empty);
        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal) { ["xs"] = Items(1)["xs"], ["m"] = built };

        Assert.Equal("{0: 0, 1: 1, 5: 0}", Evaluator.Evaluate(insert, bindings).ToString());
        Assert.Equal("{0: 0, 1: 1, 5: 0}", Evaluator.Evaluate(insert, bindings).ToString());
        Assert.Equal("{0: 0, 1: 1}", built.ToString());
        Assert.True(((MapValue)built).TryGet(Value.Of(1L), out var one));
        Assert.Equal(Value.Of(1L), one);
        Assert.False(((MapValue)built).TryGet(Value.Of(5L), out _));
    }

    [Fact]
    public void A_list_joined_twice_gives_each_join_its_own_items()
    {
        var bindings = Items(2);
        var both = Parser.Parse("[xs + [7], xs + [8]]").Expression!;
        Assert.Equal("[[0, 1, 7], [0, 1, 8]]", Evaluator.Evaluate(both, bindings).ToString());

        // The running list of a map, joined onto twice inside one run.
        var twice = Parser.Parse("xs.map(x, x).map(y, [y]).filter(l, size(l) == 1).map(l, l + [9])").Expression!;
        Assert.Equal("[[0, 9], [1, 9]]", Evaluator.Evaluate(twice, bindings).ToString());
        var shared = Parser.Parse("(xs.map(x, x) + [5]) + (xs.map(x, x) + [6])").Expression!;
        Assert.Equal("[0, 1, 5, 0, 1, 6]", Evaluator.Evaluate(shared, bindings).ToString());
    }

    [Fact]
    public void A_list_one_run_built_is_copied_by_the_next_run_that_joins_it()
    {
        var built = Evaluator.Evaluate(Parser.Parse("xs.map(x, x)").Expression!, Items(2));
        var join = Parser.Parse("ys + [9]").Expression!;
        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal) { ["ys"] = built };

        Assert.Equal("[0, 1, 9]", Evaluator.Evaluate(join, bindings).ToString());
        Assert.Equal("[0, 1, 8]", Evaluator.Evaluate(Parser.Parse("ys + [8]").Expression!, bindings).ToString());
        Assert.Equal("[0, 1]", built.ToString());
    }

    [Fact]
    public void A_joined_list_reads_only_its_own_items()
    {
        var list = (ListValue)Evaluator.Evaluate(Parser.Parse("[1] + [2]").Expression!, new Dictionary<string, Value>(StringComparer.Ordinal));

        Assert.Equal([Value.Of(1L), Value.Of(2L)], list.Items);
        Assert.Equal(Value.Of(2L), list.Items[1]);
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => list.Items[2]);
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => list.Items[-1]);
        var untyped = ((System.Collections.IEnumerable)list.Items).GetEnumerator();
        Assert.True(untyped.MoveNext());
        Assert.Equal(Value.Of(1L), untyped.Current);
    }

    [Fact]
    public void Only_a_plain_join_of_two_lists_appends()
    {
        var one = new ListExpr([new ConstantExpr(Value.Of(1L))]);
        var none = new Dictionary<string, Value>(StringComparer.Ordinal);

        Assert.Equal("error(PM0313 there is no function '_+_')", Evaluator.Evaluate(new CallExpr(one, Operators.Add, [one]), none).ToString());
        Assert.Equal("error(PM0313 there is no function '_+_')", Evaluator.Evaluate(new CallExpr(null, Operators.Add, [one]), none).ToString());
        Assert.Equal("error(PM0305 '+' can't add an int and a list)", Evaluator.Evaluate(Parser.Parse("1 + [1]").Expression!, none).ToString());
        Assert.Equal("error(PM0305 '+' can't add a list and an int)", Evaluator.Evaluate(Parser.Parse("[1] + 1").Expression!, none).ToString());
    }

    /// <summary>The bytes one call allocates on this thread, once warm: the least of three runs.</summary>
    private static long Bytes(Func<object> action)
    {
        _ = action();
        var least = long.MaxValue;
        for (var run = 0; run < 3; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            _ = action();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }

    private static long Fewest(Expr expression, IReadOnlyDictionary<string, Value> bindings)
    {
        long low = 1, high = Evaluator.DefaultStepLimit;
        Assert.False(Evaluator.Evaluate(expression, bindings, high) is ErrorValue, "the run needs more than the default limit");
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (Evaluator.Evaluate(expression, bindings, mid) is ErrorValue { Code: "PM0318" })
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }
}
