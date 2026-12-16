using Proofmark.Testing;
using Proofmark.Testing.Fakes;
using Xunit;

namespace Proofmark.Generator.Tests.Fakes;

/// <summary><c>_x.Method not called</c> holds, or fails with the calls that happened.</summary>
public sealed class NotCalled
{
    [Fact]
    public void Holds_when_the_member_never_ran()
    {
        var payments = new FakeRecord("_payments");
        _ = payments.Record("Refund", "card");

        payments.NotCalled("Charge");

        Assert.Single(payments.Calls);
    }

    [Theory]
    [InlineData(1, "PM0804 _payments.Charge was called once, with (\"card\", 1); the scenario says it was not called")]
    [InlineData(2, "PM0804 _payments.Charge was called twice, with (\"card\", 1) and (\"card\", 2); the scenario says it was not called")]
    [InlineData(3, "PM0804 _payments.Charge was called 3 times, with (\"card\", 1), (\"card\", 2) and (\"card\", 3); the scenario says it was not called")]
    public void Fails_with_every_call_that_happened(int calls, string message)
    {
        var payments = new FakeRecord("_payments");
        for (var amount = 1; amount <= calls; amount++)
        {
            _ = payments.Record("Charge", "card", amount);
        }

        var failure = Assert.Throws<ClaimFailedException>(() => payments.NotCalled("Charge"));

        Assert.Equal(message, failure.Message);
    }

    [Fact]
    public void Lists_at_most_ten_calls()
    {
        var audit = new FakeRecord("_audit");
        for (var entry = 1; entry <= 12; entry++)
        {
            _ = audit.Record("Log", entry);
        }

        var failure = Assert.Throws<ClaimFailedException>(() => audit.NotCalled("Log"));

        Assert.Equal(
            "PM0804 _audit.Log was called 12 times, with (1), (2), (3), (4), (5), (6), (7), (8), (9), (10) and 2 more; "
            + "the scenario says it was not called",
            failure.Message);
    }

    [Fact]
    public void Bounds_each_call_it_echoes()
    {
        var audit = new FakeRecord("_audit");
        _ = audit.Record("Log", new string('x', 80));

        var failure = Assert.Throws<ClaimFailedException>(() => audit.NotCalled("Log"));

        Assert.Equal(
            $"PM0804 _audit.Log was called once, with (\"{new string('x', 57)}…; the scenario says it was not called",
            failure.Message);
    }
}
