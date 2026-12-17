using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Gherkin;

/// <summary>
/// Gherkin errors in Proofmark's words: a stable code, the place, and what was expected and found. Each scenario pins
/// the whole message.
/// </summary>
public sealed class GherkinErrors
{
    [Theory]
    [InlineData(
        "not gherkin",
        "1:1",
        "PM0610 'not gherkin' can't come here; expected the end of the text, a '# language:' line, tags, 'Feature:', " +
        "a comment or a blank line")]
    [InlineData(
        "Feature: Pay\n  Scenario: ok\n    Given x\n  the card is declined",
        "4:3",
        "PM0610 'the card is declined' can't come here; expected the end of the text, a table row, a doc string " +
        "delimiter, a step, tags, 'Examples:', 'Scenario:', 'Rule:', a comment or a blank line")]
    [InlineData(
        "Feature: Pay\n  Background:\n    Given x\n  stray",
        "4:3",
        "PM0610 'stray' can't come here; expected the end of the text, a table row, a doc string delimiter, a step, " +
        "tags, 'Scenario:', 'Rule:', a comment or a blank line")]
    [InlineData(
        "Feature: Pay\n  Scenario: ok\n    Given x\n      | a |\n      \"\"\"\n      b\n      \"\"\"\n  stray",
        "8:3",
        "PM0610 'stray' can't come here; expected the end of the text, a step, tags, 'Examples:', 'Scenario:', " +
        "'Rule:', a comment or a blank line")]
    [InlineData(
        "Feature: Pay\n  Scenario: ok\n    Given x\n      \"\"\"\n      b\n      \"\"\"\n  stray",
        "7:3",
        "PM0610 'stray' can't come here; expected the end of the text, a table row, a step, tags, 'Examples:', " +
        "'Scenario:', 'Rule:', a comment or a blank line")]
    [InlineData(
        "Feature: Pay\n  Scenario: ok\n    Given x\n      \"\"\"\n      b\n      \"\"\"\n      | a |\n      \"\"\"",
        "8:7",
        "PM0610 '\"\"\"' can't come here; expected the end of the text, a table row, a step, tags, 'Examples:', " +
        "'Scenario:', 'Rule:', a comment or a blank line")]
    [InlineData(
        "Feature: Pay\n  Scenario Outline: ok\n    Given <x>\n  Examples:\n    | x |\n  stray",
        "6:3",
        "PM0610 'stray' can't come here; expected the end of the text, a table row, tags, 'Examples:', 'Scenario:', " +
        "'Rule:', a comment or a blank line")]
    [InlineData(
        "# language: en\nstray",
        "2:1",
        "PM0610 'stray' can't come here; expected tags, 'Feature:', a comment or a blank line")]
    [InlineData(
        "Feature: Pay\n  Scenario Outline: ok\n    Given x\n  @a\n  stray\n  Examples:",
        "5:3",
        "PM0610 'stray' can't come here; expected tags, 'Rule:', a comment or a blank line")]
    public void Unexpected_lines_name_what_could_come_there(string text, string at, string message) =>
        AssertError(text, "PM0610", at, message);

    [Fact]
    public void A_long_line_is_quoted_to_60_characters() =>
        AssertError(
            new string('x', 70),
            "PM0610",
            "1:1",
            $"PM0610 '{new string('x', 59)}…' can't come here; expected the end of the text, a '# language:' line, " +
            "tags, 'Feature:', a comment or a blank line");

    [Theory]
    [InlineData(
        "Feature: Pay\n  Scenario: ok\n    Given x\n      ```\n      body",
        "5:11",
        "PM0611 the doc string opened at 4:7 is never closed; close it with ``` on its own line")]
    [InlineData(
        "Feature: Pay\n  Scenario: ok\n    Given x\n  @slow",
        "4:8",
        "PM0611 the text ended too soon; expected tags, 'Rule:', a comment or a blank line")]
    public void An_early_end_says_what_was_still_open(string text, string at, string message) =>
        AssertError(text, "PM0611", at, message);

    [Fact]
    public void An_unclosed_doc_string_carries_its_opener_as_data_for_the_host()
    {
        var error = Assert.Single(GherkinParser.Parse("Feature: Pay\n  Scenario: ok\n    Given x\n      ```\n      body", TestContext.Current.CancellationToken).Diagnostics);

        Assert.Equal(
            ("4:7", "the doc string opened at pay.feature:14:7 is never closed; close it with ``` on its own line"),
            (error.Related.ToString(), error.MessageWith(p => $"pay.feature:{p.Line + 10}:{p.Column}")));
    }

    [Theory]
    [InlineData(
        "Feature: Pay\n  Scenario: ok\n    Given x\n      | a | b |\n      | c |",
        "5:7",
        "PM0612 this row has 1 cell, but the table's first row has 2 cells; every row needs the same number of cells")]
    [InlineData(
        "Feature: Pay\n  Scenario: ok\n    Given x\n      | a |\n      | b | c | d |",
        "5:7",
        "PM0612 this row has 3 cells, but the table's first row has 1 cell; every row needs the same number of cells")]
    public void Every_row_has_the_same_number_of_cells(string text, string at, string message) =>
        AssertError(text, "PM0612", at, message);

    [Fact]
    public void A_tag_has_no_whitespace() =>
        AssertError(
            "Feature: Pay\n  @ok @a b @c\n  Scenario: ok",
            "PM0613",
            "2:7",
            "PM0613 '@a b' is not a tag: a tag can't contain whitespace");

    [Fact]
    public void Only_English_is_read() =>
        AssertError(
            "# language: fr\nFonctionnalité: Payer",
            "PM0614",
            "1:1",
            "PM0614 'fr' is not a supported language; Proofmark reads English Gherkin only");

    [Theory]
    [InlineData("an")]
    [InlineData("An")]
    public void A_language_may_start_with_the_first_letter(string language) =>
        AssertError(
            $"# language: {language}\nFeature: Pay",
            "PM0614",
            "1:1",
            $"PM0614 '{language}' is not a supported language; Proofmark reads English Gherkin only");

    [Fact]
    public void A_language_line_starts_with_a_hash() =>
        AssertError(
            "language: fr\nFeature: Pay",
            "PM0610",
            "1:1",
            "PM0610 'language: fr' can't come here; expected the end of the text, a '# language:' line, tags, " +
            "'Feature:', a comment or a blank line");

    [Fact]
    public void A_cancelled_read_stops() =>
        Assert.Throws<OperationCanceledException>(() => GherkinParser.Parse("Feature: f\n", new CancellationToken(canceled: true)));

    [Fact]
    public void Null_text_is_a_programming_error() =>
        Assert.Throws<ArgumentNullException>(() => GherkinParser.Parse(null!, TestContext.Current.CancellationToken));

    private static void AssertError(string text, string code, string at, string message)
    {
        var result = GherkinParser.Parse(text, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Document);
        var error = result.Diagnostics[0];
        Assert.Equal((code, at, message), (error.Code, error.Position.ToString(), error.ToString()));
    }
}
