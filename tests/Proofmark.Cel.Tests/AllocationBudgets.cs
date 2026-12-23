using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

// Budgets allow about 20% above measured allocations. Explain intentional increases alongside the change.
public sealed class AllocationBudgets
{
    private static readonly IReadOnlyDictionary<string, Value> NoBindings = new Dictionary<string, Value>(StringComparer.Ordinal);

    public static TheoryData<string, string, int, int, int, int> Expressions() => new()
    {
        // Parse rose about 330 bytes with e8dca0c, which copies each node's list inputs into a read-only array.
        // Lex and parse rose further because LexResult and ParseResult snapshot their tokens and diagnostics.
        // expression,                                            value,     lex,  parse, check, evaluate
        { "1 + 2 * 3 - (4 / 2) % 3 < 10 && !(false || false)",    "true",    2900, 5800, 3600, 2500 },
        { "[1, 2, 3].map(x, x * 2) == [2, 4, 6]",                 "true",    4300, 7600, 1900, 5400 },
        { "{'a': 1, 'b': 2}['b'] > 1 ? 'big' : 'small'",          "\"big\"", 4200, 5900, 2100, 1800 },
        { "'proof' + 'mark' in ['proofmark'] && size('ab') == 2", "true",    4300, 6700, 2400, 2000 },
        { "[{'b': {'c': 1}}].all(a, a.b.c == 1 && has(a.b))",     "true",    5000, 9500, 2000, 2900 },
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

    // Take the lowest of three warm runs to exclude one-off allocations.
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
