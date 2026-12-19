using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>StandIns, runtime half: stand-ins record their calls in a call log, and a call reads as claim notation.</summary>
public sealed class StandInCalls
{
    [Fact]
    public void Calls_are_recorded_in_order_and_read_as_claim_notation()
    {
        var log = new CallLog();

        var first = log.Record("f", [1, "a"]);
        _ = log.Record("g", []);
        _ = log.Record("f", [2, null]);

        Assert.Equal("f(1, \"a\")", first.ToString());
        Assert.Equal(["f(1, \"a\")", "g()", "f(2, null)"], log.Calls.Select(c => c.ToString()));
        Assert.Equal(["(1, \"a\")", "(2, null)"], log.CallsTo("f").Select(c => c.ArgumentText));
        Assert.True(log.WasCalled("g"));
        Assert.False(log.WasCalled("h"));
        Assert.Equal(("f", 2), (first.Name, first.Arguments.Count));
    }

    [Fact]
    public void A_call_matches_the_arguments_a_claim_names()
    {
        var call = new CallLog().Record("errorFunc", [new List<string> { "sold out" }]);

        Assert.True(call.Matches([new List<string> { "sold out" }]));
        Assert.False(call.Matches([new List<string> { "declined" }]));
        Assert.False(call.Matches([]));
        Assert.False(call.Matches(null!));
    }

    [Fact]
    public void An_array_or_null_argument_stays_one_argument()
    {
        var log = new CallLog();
        string[] errors = ["sold out", "declined"];

        Assert.Equal("f([\"sold out\", \"declined\"])", log.Record("f", [errors]).ToString());
        Assert.Equal("g(null)", log.Record("g", [null]).ToString());
        Assert.True(log.Calls[1].Matches([null]));
    }

    [Fact]
    public void Matching_compares_values_in_full_not_as_bounded_for_messages()
    {
        var eleven = Enumerable.Range(1, 11).ToList();
        var call = new CallLog().Record("f", [eleven, new string('a', 61)]);

        Assert.False(call.Matches([Enumerable.Range(1, 10).Append(99).ToList(), new string('a', 61)]));
        Assert.False(call.Matches([eleven, new string('a', 60) + "b"]));
        Assert.True(call.Matches([Enumerable.Range(1, 11).ToList(), new string('a', 61)]));
        Assert.True(new CallLog().Record("g", [new Dictionary<string, int> { ["a"] = 1 }]).Matches([new Dictionary<string, int> { ["a"] = 1 }]));
    }

    [Fact]
    public void Matching_compares_type_and_value_not_the_printed_text()
    {
        var call = new CallLog().Record("f", [1, new Shown(1)]);

        Assert.Equal("f(1, shown)", call.ToString());
        Assert.True(call.Matches([1, new Shown(1)]));
        Assert.False(call.Matches([1L, new Shown(1)]));
        Assert.False(call.Matches([1m, new Shown(1)]));
        Assert.False(call.Matches([1, new Shown(2)]));
        Assert.False(call.Matches(["1", new Shown(1)]));
        Assert.False(call.Matches([null, new Shown(1)]));
        Assert.False(new CallLog().Record("g", ["1", null]).Matches([1, null]));
        Assert.False(new CallLog().Record("g", [null]).Matches(["null"]));
    }

    [Fact]
    public void Matching_compares_sequences_maps_and_tuples_item_by_item()
    {
        var call = new CallLog().Record("f", [new List<int> { 1, 2 }, new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, (1, new List<int> { 3 })]);

        Assert.True(call.Matches([new List<int> { 1, 2 }, new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 }, (1, new List<int> { 3 })]));
        Assert.False(call.Matches([new List<long> { 1, 2 }, new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, (1, new List<int> { 3 })]));
        Assert.False(call.Matches([new List<int> { 1 }, new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, (1, new List<int> { 3 })]));
        Assert.False(call.Matches([new List<int> { 1, 2 }, new Dictionary<string, int> { ["a"] = 1, ["c"] = 2 }, (1, new List<int> { 3 })]));
        Assert.False(call.Matches([new List<int> { 1, 2 }, new Dictionary<string, int> { ["a"] = 1, ["b"] = 3 }, (1, new List<int> { 3 })]));
        Assert.False(call.Matches([new List<int> { 1, 2 }, new Dictionary<string, int> { ["a"] = 1 }, (1, new List<int> { 3 })]));
        Assert.False(call.Matches([new List<int> { 1, 2 }, new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, (1, new List<int> { 4 })]));
        Assert.False(call.Matches([new List<int> { 1, 2 }, new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, (1, new List<int> { 3 }, 5)]));
        Assert.False(new CallLog().Record("g", [1]).Matches([new Dictionary<int, int> { [1] = 1 }]));
        Assert.False(new CallLog().Record("g", [1]).Matches([(1, 1)]));
        Assert.False(new CallLog().Record("g", [1]).Matches([new List<int> { 1 }]));
    }

    [Fact]
    public async Task Calls_from_many_tasks_at_once_are_all_recorded()
    {
        const int Tasks = 8;
        const int Each = 5000;
        var log = new CallLog();
        await Parallel.ForEachAsync(
            Enumerable.Range(0, Tasks),
            new ParallelOptions { MaxDegreeOfParallelism = Tasks, CancellationToken = TestContext.Current.CancellationToken },
            async (task, cancellationToken) =>
            {
                await Task.Yield();
                for (var call = 0; call < Each; call++)
                {
                    _ = log.Record("f", [task, call]);
                    if (call % 500 == 0)
                    {
                        Assert.True(log.WasCalled("f"));
                        Assert.NotEmpty(log.CallsTo("f"));
                        Assert.NotEmpty(log.Calls);
                    }
                }
            });

        Assert.Equal(
            Enumerable.Range(0, Tasks).SelectMany(task => Enumerable.Range(0, Each).Select(call => $"f({task}, {call})")).Order(StringComparer.Ordinal),
            log.Calls.Select(call => call.ToString()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Recording_needs_a_name_and_arguments()
    {
        var log = new CallLog();

        Assert.Equal("name", Assert.Throws<ArgumentNullException>(() => log.Record(null!, [])).ParamName);
        Assert.Equal("arguments", Assert.Throws<ArgumentNullException>(() => log.Record("f", null!)).ParamName);
    }

    /// <summary>A value whose text says nothing about it: two of them read the same and are still different.</summary>
    private sealed record Shown(int Id)
    {
        public override string ToString() => "shown";
    }
}
