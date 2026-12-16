using System.Globalization;
using Proofmark.Testing.Gherkin;
using Xunit;

namespace Proofmark.Generator.Tests.Gherkin;

/// <summary>A <c>Then</c> predicate that does not hold shows the values its subject had.</summary>
public sealed class ThenForms
{
    [Fact]
    public void A_failed_predicate_shows_its_subject() =>
        Assert.Equal(
            "PM0702 Then response.total > 0 does not hold: total is -5",
            GherkinMessages.PredicateFailed("response.total > 0", [new("total", "-5")]));

    [Fact]
    public void A_failed_predicate_shows_every_value_it_reads_in_order() =>
        Assert.Equal(
            "PM0702 Then a < b does not hold: a is 2, b is 1",
            GherkinMessages.PredicateFailed("a < b", [new("a", "2"), new("b", "1")]));

    [Fact]
    public void A_predicate_that_reads_nothing_shows_nothing() =>
        Assert.Equal("PM0702 Then false does not hold", GherkinMessages.PredicateFailed("false", []));

    [Fact]
    public void Ten_values_are_shown_and_the_rest_counted() =>
        Assert.Equal(
            "PM0702 Then all() does not hold: v1 is 1, v2 is 2, v3 is 3, v4 is 4, v5 is 5, v6 is 6, v7 is 7, v8 is 8, v9 is 9, v10 is 10, and 2 more",
            GherkinMessages.PredicateFailed("all()", Values(12)));

    [Fact]
    public void Exactly_ten_values_are_all_shown() =>
        Assert.Equal(
            "PM0702 Then all() does not hold: v1 is 1, v2 is 2, v3 is 3, v4 is 4, v5 is 5, v6 is 6, v7 is 7, v8 is 8, v9 is 9, v10 is 10",
            GherkinMessages.PredicateFailed("all()", Values(10)));

    [Fact]
    public void A_long_value_is_cut_at_sixty_characters() =>
        Assert.Equal(
            "PM0702 Then size(s) < 3 does not hold: s is " + new string('s', 60) + "…",
            GherkinMessages.PredicateFailed("size(s) < 3", [new("s", new string('s', 80))]));

    private static List<KeyValuePair<string, string>> Values(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new KeyValuePair<string, string>("v" + i, i.ToString(CultureInfo.InvariantCulture)))];
}
