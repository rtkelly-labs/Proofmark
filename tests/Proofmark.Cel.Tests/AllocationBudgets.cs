using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// How many bytes each stage may allocate for fixed expressions. Allocation is deterministic, unlike time, so this is
/// the performance gate a pull request can hold; the timings live in benchmarks/. A budget is the measured figure
/// with about a fifth of headroom: a change that lexes twice, or puts LINQ back in a hot loop, breaks it. When a
/// change is meant to cost more, raise the budget in the same commit and say why.
/// </summary>
public sealed class AllocationBudgets
{
    private static readonly IReadOnlyDictionary<string, Value> NoBindings = new Dictionary<string, Value>(StringComparer.Ordinal);

    /// <summary>An expression for each part of the grammar the claims use most, and each stage's budget in bytes.</summary>
    public static TheoryData<string, string, int, int, int, int> Expressions() => new()
    {
        // Parse rose about 330 bytes with e8dca0c, which copies each node's list inputs into a read-only array.
        // Lex and parse rose again when LexResult, ParseResult and ExprType froze their collections at the boundary.
        // expression,                                            value,     lex,  parse, check, evaluate
        { "1 + 2 * 3 - (4 / 2) % 3 < 10 && !(false || false)",    "true",    3000, 5900, 3600, 2500 },
        { "[1, 2, 3].map(x, x * 2) == [2, 4, 6]",                 "true",    4400, 7800, 1900, 5400 },
        { "{'a': 1, 'b': 2}['b'] > 1 ? 'big' : 'small'",          "\"big\"", 4300, 6100, 2500, 1800 },
        { "'proof' + 'mark' in ['proofmark'] && size('ab') == 2", "true",    3500, 6800, 2400, 2000 },
        { "[{'b': {'c': 1}}].all(a, a.b.c == 1 && has(a.b))",     "true",    5800, 10100, 2000, 2900 },
    };

    [Theory]
    [MemberData(nameof(Expressions))]
    public void Each_stage_stays_within_its_budget(string expression, string value, int lex, int parse, int check, int evaluate)
    {
        var source = new Source(expression);
        var parsed = Parser.Parse(source);
        Assert.True(parsed.Succeeded, string.Join("\n", parsed.Diagnostics));
        Assert.True(Checker.Check(parsed, Shape.Empty).Succeeded, expression);
        Assert.Equal(value, Evaluator.Evaluate(parsed.Expression!, NoBindings).ToString());

        var measured = new[]
        {
            ("lex", Bytes(() => Lexer.Tokenize(source)), lex),
            ("parse", Bytes(() => Parser.Parse(source)), parse),
            ("check", Bytes(() => Checker.Check(parsed, Shape.Empty)), check),
            ("evaluate", Bytes(() => Evaluator.Evaluate(parsed.Expression!, NoBindings)), evaluate),
        };

        Assert.All(measured, m => Assert.True(m.Item2 <= m.Item3, $"{m.Item1} of {expression} allocated {m.Item2} bytes; its budget is {m.Item3}"));
    }

    /// <summary>The bytes one call allocates on this thread, once warm: the least of three runs, so a one-off can't count.</summary>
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
}
