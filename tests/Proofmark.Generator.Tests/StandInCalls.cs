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

        var first = log.Record("f", 1, "a");
        _ = log.Record("g");
        _ = log.Record("f", 2, null);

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
        var call = new CallLog().Record("errorFunc", new List<string> { "sold out" });

        Assert.True(call.Matches(new List<string> { "sold out" }));
        Assert.False(call.Matches(new List<string> { "declined" }));
        Assert.False(call.Matches());
        Assert.False(call.Matches(null!));
    }

    [Fact]
    public void Recording_needs_a_name_and_arguments()
    {
        var log = new CallLog();

        Assert.Throws<ArgumentNullException>(() => log.Record(null!));
        Assert.Throws<ArgumentNullException>(() => log.Record("f", null!));
    }
}
