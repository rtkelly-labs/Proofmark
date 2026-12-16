using CsCheck;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Gherkin;
using Xunit;

namespace Proofmark.Generator.Tests.Gherkin;

/// <summary>
/// A feature's scenarios become tests whose names and traits are visible in the test explorer: a method named after
/// each title, a display name from feature to scenario, and a trait for every tag above the test.
/// </summary>
public sealed class FeatureFiles
{
    [Theory]
    [InlineData("Pay with a declined card", 3, "PayWithADeclinedCard")]
    [InlineData("pay   twice -- quickly!", 3, "PayTwiceQuickly")]
    [InlineData("2 items, 1 coupon", 3, "_2Items1Coupon")]
    [InlineData("Café crème", 3, "CaféCrème")]
    [InlineData("camelCase stays", 3, "CamelCaseStays")]
    [InlineData("", 12, "ScenarioAtLine12")]
    [InlineData("--- !", 7, "ScenarioAtLine7")]
    public void A_scenario_title_names_its_test_method(string title, int line, string method) =>
        Assert.Equal(method, GherkinNames.MethodName(title, line));

    [Theory]
    [InlineData("Pay|Refund", "Pay|Refund")]
    [InlineData("Pay|Pay|Pay", "Pay|Pay_2|Pay_3")]
    [InlineData("Pay|Pay|Pay_2", "Pay|Pay_3|Pay_2")]
    [InlineData("Pay_2|Pay|Pay", "Pay_2|Pay|Pay_3")]
    public void Repeated_titles_get_the_first_free_suffix(string names, string unique) =>
        Assert.Equal(unique.Split('|'), GherkinNames.Unique(names.Split('|')));

    [Theory]
    [InlineData("Checkout", "Declined cards", "Pay", "Checkout › Declined cards › Pay")]
    [InlineData("Checkout", "", "Pay", "Checkout › Pay")]
    [InlineData("  Checkout ", "   ", " Pay ", "Checkout › Pay")]
    [InlineData("", "", "Pay", "Pay")]
    public void A_display_name_runs_from_feature_to_scenario(string feature, string rule, string scenario, string display) =>
        Assert.Equal(display, GherkinNames.DisplayName(feature, rule, scenario));

    [Theory]
    [InlineData("@smoke", "Category=smoke")]
    [InlineData("smoke", "Category=smoke")]
    [InlineData("@owner:payments", "owner=payments")]
    [InlineData("@issue:PM:12", "issue=PM:12")]
    [InlineData("@:odd", "Category=:odd")]
    [InlineData("@odd:", "Category=odd:")]
    public void A_tag_is_a_category_or_a_named_trait(string tag, string trait) =>
        Assert.Equal(trait, GherkinTraits.FromTag(tag).ToString());

    [Fact]
    public void A_test_carries_every_level_s_tags_once_outermost_first()
    {
        var traits = GherkinTraits.FromTags(
            ["@checkout", "@owner:payments"],
            ["@smoke"],
            ["@smoke", "@slow", "@checkout"],
            ["@owner:payments", "@declined"]);

        Assert.Equal(
            ["Category=checkout", "owner=payments", "Category=smoke", "Category=slow", "Category=declined"],
            traits.Select(t => t.ToString()));
    }

    [Fact]
    public void Traits_are_equal_by_name_and_value()
    {
        var smoke = new GherkinTrait("Category", "smoke");

        Assert.True(smoke == GherkinTraits.FromTag("@smoke"));
        Assert.True(smoke != new GherkinTrait("Category", "slow"));
        Assert.True(smoke != new GherkinTrait("Kind", "smoke"));
        Assert.False(smoke.Equals((object)"Category=smoke"));
        Assert.True(smoke.Equals((object)GherkinTraits.FromTag("smoke")));
        Assert.Equal(smoke.GetHashCode(), GherkinTraits.FromTag("smoke").GetHashCode());
        Assert.Equal("Category", smoke.Name);
        Assert.Equal("smoke", smoke.Value);
    }

    [Fact]
    public void Any_title_names_a_valid_method() =>
        Gen.String.Sample(title => SyntaxFacts.IsValidIdentifier(GherkinNames.MethodName(title, 1)));

    [Fact]
    public void Unique_names_are_distinct_and_keep_each_first_name() =>
        Gen.OneOfConst("Pay", "Pay_2", "Pay_3", "Refund", "Refund_2").List[0, 12].Sample(names =>
        {
            var unique = GherkinNames.Unique(names);
            return unique.Count == names.Count
                && unique.Distinct(StringComparer.Ordinal).Count() == unique.Count
                && names.Distinct(StringComparer.Ordinal).All(name => unique[names.IndexOf(name)] == name);
        });
}
