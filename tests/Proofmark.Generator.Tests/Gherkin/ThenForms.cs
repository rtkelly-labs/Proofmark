using Proofmark.Testing;
using Proofmark.Testing.Gherkin;
using Xunit;

namespace Proofmark.Generator.Tests.Gherkin;

/// <summary>A <c>Then</c> predicate that does not hold shows the values its subject had.</summary>
public sealed class ThenForms
{
    private static string Message(Action fail) => Assert.Throws<ClaimFailedException>(fail).Message;

    [Fact]
    public void A_failed_predicate_shows_its_subject() =>
        Assert.Equal("PM0702 Then response.total > 0 does not hold: total is -5", Message(() => ScenarioVerdict.DoesNotHold("response.total > 0", ("total", -5))));

    [Fact]
    public void A_failed_predicate_shows_every_value_it_reads_in_order() =>
        Assert.Equal("PM0702 Then a < b does not hold: a is 2, b is \"x\"", Message(() => ScenarioVerdict.DoesNotHold("a < b", ("a", 2), ("b", "x"))));

    [Fact]
    public void A_predicate_that_reads_nothing_shows_nothing()
    {
        var failure = Assert.Throws<ClaimFailedException>(() => ScenarioVerdict.DoesNotHold("false"));

        Assert.Equal("PM0702 Then false does not hold", failure.Message);
        Assert.Equal("PM0702", failure.Code);
        Assert.Equal("subject", Assert.Throws<ArgumentNullException>(() => ScenarioVerdict.DoesNotHold("false", null!)).ParamName);
    }

    [Fact]
    public void Ten_values_are_shown_and_the_rest_counted() =>
        Assert.Equal(
            "PM0702 Then all() does not hold: v1 is 1, v2 is 2, v3 is 3, v4 is 4, v5 is 5, v6 is 6, v7 is 7, v8 is 8, v9 is 9, v10 is 10, and 2 more",
            Message(() => ScenarioVerdict.DoesNotHold("all()", Values(12))));

    [Fact]
    public void Exactly_ten_values_are_all_shown() =>
        Assert.Equal(
            "PM0702 Then all() does not hold: v1 is 1, v2 is 2, v3 is 3, v4 is 4, v5 is 5, v6 is 6, v7 is 7, v8 is 8, v9 is 9, v10 is 10",
            Message(() => ScenarioVerdict.DoesNotHold("all()", Values(10))));

    private static (string Name, object? Value)[] Values(int count) =>
        [.. Enumerable.Range(1, count).Select(i => ("v" + i, (object?)i))];
}
