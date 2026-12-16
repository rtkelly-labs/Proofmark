using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Gherkin;

/// <summary>Reading rules that Cucumber's test data does not pin on its own.</summary>
public sealed class GherkinReading
{
    [Fact]
    public void Columns_count_utf16_units_as_roslyn_does()
    {
        var feature = Feature("Feature: Pay\n  Scenario: ok\n    Given x\n      | 💳 | 💶 |");

        var cells = Assert.IsType<Scenario>(feature.Children[0]).Steps[0].DataTable!.Rows[0].Cells;

        Assert.Equal(["4:9 💳", "4:14 💶"], cells.Select(cell => $"{cell.Location} {cell.Value}"));
    }

    [Fact]
    public void Step_text_is_located_past_the_keyword_gap()
    {
        var step = Assert.IsType<Scenario>(Feature("Feature: Pay\n  Scenario: ok\n    When  f(1)").Children[0]).Steps[0];

        Assert.Equal(("f(1)", "3:11"), (step.Text, step.TextLocation.ToString()));
    }

    [Fact]
    public void Equal_texts_parse_to_equal_documents()
    {
        const string Text = "@a\nFeature: Pay\n  Rule: r\n    Background:\n      Given a\n    Scenario Outline: s\n" +
            "      Given <x>\n        | 1 |\n        \"\"\"\n        doc\n        \"\"\"\n    Examples:\n      | x |\n      | 1 |\n# c";

        Assert.Equal(GherkinParser.Parse(Text, TestContext.Current.CancellationToken), GherkinParser.Parse(Text, TestContext.Current.CancellationToken));
        Assert.NotEqual(GherkinParser.Parse(Text, TestContext.Current.CancellationToken), GherkinParser.Parse(Text + "!", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("# language: en")]
    [InlineData("#language:en")]
    [InlineData("  #  language  :  en  ")]
    public void The_language_line_may_name_English(string line) =>
        Assert.Equal("Pay", Feature($"{line}\nFeature: Pay").Name);

    [Theory]
    [InlineData("# a comment")]
    [InlineData("# language")]
    [InlineData("# language en")]
    [InlineData("# language:")]
    [InlineData("# language: en gb")]
    [InlineData("# language: Ab9")]
    [InlineData("# langwage: fr")]
    public void Other_comment_lines_are_comments(string line)
    {
        var result = GherkinParser.Parse($"{line}\nFeature: Pay", TestContext.Current.CancellationToken);

        Assert.Equal([line], result.Document!.Comments.Select(comment => comment.Text));
    }

    [Fact]
    public void Language_names_may_hold_letters_dashes_and_underscores()
    {
        var result = GherkinParser.Parse("# language: Zz-y_Q\nFeature: Pay", TestContext.Current.CancellationToken);

        Assert.Equal(
            "PM0614 'Zz-y_Q' is not a supported language; Proofmark reads English Gherkin only",
            result.Diagnostics[0].ToString());
    }

    [Fact]
    public void A_comment_ends_a_tag_line_at_its_first_hash() =>
        Assert.Equal(["@a"], Feature("@a #note #more\nFeature: Pay").Tags.Select(tag => tag.Name));

    [Theory]
    [InlineData("Business Need")]
    [InlineData("Ability")]
    public void A_feature_may_be_a_business_need_or_an_ability(string keyword)
    {
        var feature = Feature($"{keyword}: Pay\n  Scenario: s\n    When f()\n    Then 1");

        Assert.Equal((keyword, "Pay"), (feature.Keyword, feature.Name));
    }

    [Fact]
    public void An_outline_may_be_a_template_and_its_examples_scenarios()
    {
        var feature = Feature("Feature: Pay\n  Scenario Template: s\n    When f(<a>)\n    Then 1\n    Scenarios: e\n      | a |\n      | 1 |");

        var outline = Assert.IsType<Scenario>(Assert.Single(feature.Children));
        Assert.Equal(("Scenario Template", "Scenarios", "e"), (outline.Keyword, outline.Examples[0].Keyword, outline.Examples[0].Name));
    }

    [Fact]
    public void A_bare_at_sign_is_not_a_tag() =>
        Assert.Equal(["@a"], Feature("@ @a\nFeature: Pay").Tags.Select(tag => tag.Name));

    [Fact]
    public void Tags_may_follow_a_language_line() =>
        Assert.Equal(["@a"], Feature("# language: en\n@a\nFeature: Pay").Tags.Select(tag => tag.Name));

    [Fact]
    public void Tags_may_span_lines_at_every_level()
    {
        var feature = Feature(
            "@f1\n@f2\nFeature: Pay\n  @r1\n  @r2\n  Rule: r\n    @s1\n    @s2\n    Scenario Outline: s\n" +
            "      Given <x>\n    @e1\n    @e2\n    Examples:\n      | x |");

        var rule = Assert.IsType<Rule>(feature.Children[0]);
        var scenario = Assert.IsType<Scenario>(rule.Children[0]);
        Assert.Equal(
            ["@f1 @f2", "@r1 @r2", "@s1 @s2", "@e1 @e2"],
            [Names(feature.Tags), Names(rule.Tags), Names(scenario.Tags), Names(scenario.Examples[0].Tags)]);
    }

    private static string Names(IReadOnlyList<Tag> tags) => string.Join(" ", tags.Select(tag => tag.Name));

    private static Feature Feature(string text)
    {
        var result = GherkinParser.Parse(text, TestContext.Current.CancellationToken);
        Assert.Empty(result.Diagnostics);
        return result.Document!.Feature!;
    }
}
