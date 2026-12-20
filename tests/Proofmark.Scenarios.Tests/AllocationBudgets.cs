using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests;

/// <summary>
/// How many bytes each reader may allocate for fixed inputs. Allocation is deterministic, unlike time, so this is the
/// performance gate a pull request can hold; the timings live in benchmarks/. A budget is the measured figure with
/// about a fifth of headroom: a change that lexes a claim part twice, or builds a fixed table per line, breaks it. When
/// a change is meant to cost more, raise the budget in the same commit and say why.
/// </summary>
public sealed class AllocationBudgets
{
    private const string Block = """
        seed: 0, [5, 2, 3] ── FoldUntil(capAt9) ──▶ 7    stops when aggrFunc gives None (5 + 2 + 3 > 9)
        seed: 0, [] ── FoldUntil(capAt9) ──▶ 0
        Some(2) ── Map(x => x + 1) ──▶ Some(3)    (f not called)
        """;

    private const string Feature = """
        @billing
        Feature: Checkout
          Background:
            Given _stock.Has(1) == true

          Scenario: a paid order is settled
            Given _payments.Charge(card, 3) == Ok(3)
            When cart, card ── _orders.Place(cart, card)
            Then Ok(3)

          Scenario Outline: totals
            When <items> ── Total()
            Then <total>

            Examples:
              | items     | total |
              | []        | 0     |
              | [1, 2]    | 3     |
              | [5, 5, 5] | 15    |
        """;

    // The claim readers rose because every parsed expression now snapshots its lexed tokens and diagnostics,
    // and the claim records copy their collections at the boundary.
    /// <summary>Each reader, its input, and its budget in bytes.</summary>
    public static TheoryData<string, int> Readers() => new()
    {
        { "a claim line", 12_400 },
        { "a claim block", 36_700 },
        { "very_long.feature", 1_148_000 },
        { "a feature with an outline", 12_900 },
        { "a feature read as claims", 59_600 },
    };

    [Theory]
    [MemberData(nameof(Readers))]
    public void Each_reader_stays_within_its_budget(string reader, int budget)
    {
        var read = Reader(reader);
        _ = read();

        var allocated = Bytes(read);

        Assert.True(allocated <= budget, $"{reader} allocated {allocated} bytes; its budget is {budget}");
    }

    [Fact]
    public void The_inputs_read_as_intended()
    {
        _ = Assert.IsType<Claim>(ClaimParser.ParseLine("seed: 10, [5, 2, 3] ── FoldAsync((a, b) => a + b) ──▶ 20", new Position(1, 1)).Line);
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(3, ClaimParser.ParseBlock(Block, new Position(1, 1), token).Claims.Count);
        Assert.Empty(GherkinParser.Parse(Feature, token).Diagnostics);
        var scenarios = ScenarioParser.Parse(Feature, token);
        Assert.Empty(scenarios.Diagnostics);
        Assert.Equal(2, scenarios.Claims.Count);
    }

    private static Func<object> Reader(string reader) => reader switch
    {
        "a claim line" => () => ClaimParser.ParseLine("seed: 10, [5, 2, 3] ── FoldAsync((a, b) => a + b) ──▶ 20", new Position(1, 1)),
        "a claim block" => () => ClaimParser.ParseBlock(Block, new Position(1, 1)),
        "very_long.feature" => VeryLong(),
        "a feature with an outline" => () => GherkinParser.Parse(Feature),
        _ => () => ScenarioParser.Parse(Feature),
    };

    private static Func<object> VeryLong()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Gherkin", "testdata", "good", "very_long.feature"));
        return () => GherkinParser.Parse(text);
    }

    /// <summary>The bytes one call allocates on this thread, once warm: the least of three runs, so a one-off can't count.</summary>
    private static long Bytes(Func<object> action)
    {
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
