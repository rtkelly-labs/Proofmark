using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;
using Proofmark.Scenarios.Tests.Model;
using Xunit;

namespace Proofmark.Scenarios.Tests.Scenarios;

/// <summary>A scenario and its one-line form give the same claim; Background, rules and tags carry through.</summary>
public sealed class ClaimRecord
{
    [Theory]
    [InlineData(
        "cart, card ── _orders.Place(cart, card) ──▶ Err(402)    given _payments.Charge(card, amount) == Err(Declined)",
        "Given _payments.Charge(card, amount) == Err(Declined)\nWhen cart, card ── _orders.Place(cart, card)\nThen Err(402)")]
    [InlineData("Parse(\"1\") ──▶ Ok(1)", "When Parse(\"1\")\nThen Ok(1)")]
    [InlineData(
        "Some(1) ── Switch(f, g) ──▶ f(1) runs    (g not called)",
        "When Some(1) ── Switch(f, g)\nThen f(1) runs\nAnd g not called")]
    [InlineData("[] ── Reduce() ──▶ throws ArgumentException", "When [] ── Reduce()\nThen throws ArgumentException")]
    [InlineData(
        "pet ── createPet(pet) ──▶ Conflict    given createPet(pet) ──▶ Created    given h() == 1",
        "Given createPet(pet) ──▶ Created\nAnd h() == 1\nWhen pet ── createPet(pet)\nThen Conflict")]
    [InlineData("seed: 10, [5, 2, 3] ── Fold(f) ──▶ 20", "When seed: 10, [5, 2, 3] ── Fold(f)\n* Then 20")]
    [InlineData(
        "a ── f(a) ──▶ Ok(1)    every failure kept",
        "every failure kept\n\nWhen a ── f(a)\nThen Ok(1)")]
    public void A_scenario_and_its_one_line_form_give_equal_claims(string line, string steps)
    {
        var fromLine = Assert.IsType<Claim>(ClaimParser.ParseLine(line, new Position(1, 1)).Line);

        var fromScenario = Assert.Single(Claims("Feature: f\n  Scenario: s\n    " + steps.Replace("\n", "\n    ", StringComparison.Ordinal).Replace("* Then", "Then", StringComparison.Ordinal)));

        Assert.Equal(Meaning.Of(fromLine), Meaning.Of(fromScenario));
    }

    [Fact]
    public void Background_steps_come_first_and_rules_add_their_own()
    {
        const string Feature = """
            @pay
            Feature: Paying
              Background:
                Given a() == 1

              Scenario: outside
                Given b() == 2
                When f()
                Then 1

              @rule
              Rule: Declines
                Background:
                  Given c() == 3

                @slow
                Scenario: inside
                  When g()
                  Then 2
                  But 3
            """;

        var claims = Claims(Feature);

        Assert.Equal(
            ["given a() == 1 & b() == 2  when f()  then 1", "given a() == 1 & c() == 3  when g()  then 2 & 3"],
            claims.Select(Meaning.Of));
        Assert.Equal(
            ("Paying", "Declines", "inside", "@pay", "@rule", "@slow", "17:5"),
            (claims[1].Origin.Feature, claims[1].Origin.Rule, claims[1].Origin.Scenario, claims[1].Origin.FeatureTags[0].Name,
                claims[1].Origin.RuleTags[0].Name, claims[1].Origin.ScenarioTags[0].Name, claims[1].Location.ToString()));
        Assert.Equal((null, 0), (claims[0].Origin.Rule, claims[0].Origin.RuleTags.Count));
    }

    [Fact]
    public void A_named_given_in_a_Background_is_a_definition_its_scenarios_use_by_name()
    {
        const string Feature = """
            Feature: Limits
              Background:
                Given (big = Limit() == 100)
                And a() == 1

              Scenario: uses it
                Given big
                When f()
                Then 1

              Rule: r
                Background:
                  Given (small = Limit() < 10)

                Scenario: inner
                  Given small
                  And big
                  And (tiny = Limit() < 2)
                  And other
                  When g()
                  Then 2
            """;

        Assert.Equal(
            ["given a() == 1 & big=Limit() == 100  when f()  then 1", "given a() == 1 & small=Limit() < 10 & big=Limit() == 100 & tiny=Limit() < 2 & other  when g()  then 2"],
            Claims(Feature).Select(Meaning.Of));
    }

    [Fact]
    public void Description_lines_are_prose_notes_where_they_sit()
    {
        const string Feature = "Feature: f\n  Scenario: s\n\n    # why\n    every failure kept\n\n      in order\n    When f()\n    Then 1\n";

        var notes = Assert.Single(Claims(Feature)).Notes;

        Assert.Equal(
            ["every failure kept 5:5 40-58", "in order 7:7 66-74"],
            notes.Select(note => $"{note.Text.Text} {note.Text.Position} {note.Text.Span.Start}-{note.Text.Span.End}"));
        Assert.Equal("every failure kept", Feature[40..58]);
    }

    /// <summary>Found by fuzzing: blank lines after a comment belong to the description, and read past the file's end.</summary>
    [Fact]
    public void Description_lines_after_a_comment_and_blank_lines_sit_where_they_are()
    {
        const string Feature = "Feature: f\n  Scenario: s\n    # why\n\n\n    every failure kept\n    # and\n      in order\n    When f()\n    Then 1\n";

        var notes = Assert.Single(Claims(Feature)).Notes;

        Assert.Equal(
            ["every failure kept 6:5 41-59", "in order 8:7 76-84"],
            notes.Select(note => $"{note.Text.Text} {note.Text.Position} {note.Text.Span.Start}-{note.Text.Span.End}"));
        Assert.Equal(("every failure kept", "in order"), (Feature[41..59], Feature[76..84]));
    }

    [Fact]
    public void An_outline_keeps_its_examples_as_expressions()
    {
        const string Feature = """
            Feature: f
              Scenario Outline: adds
                When <a> ── Add(<b>)
                Then <sum>

                @edge
                Examples: small
                  | a | b    | sum |
                  | 1 | 2    | 3   |
                  | 0 | -1   | -1  |

                Examples:
                  | a | b | sum |
            """;

        var claim = Assert.Single(Claims(Feature));

        Assert.Equal("when a ── Add(b)  then sum", Meaning.Of(claim));
        Assert.Equal(("<a>", "<sum>"), (claim.When.Inputs[0].Value.Text, claim.Then[0].Text.Text));
        var small = claim.Examples[0];
        Assert.Equal(("small", "@edge", "a, b, sum", "7:5"), (small.Name, small.Tags[0].Name, string.Join(", ", small.Columns), small.Location.ToString()));
        Assert.Equal(["1 2 3", "0 -1 -1"], small.Rows.Select(row => string.Join(" ", row.Select(cell => cell.Expression!.ToString()))));
        Assert.Equal("10:13", small.Rows[1][1].Position.ToString());
        Assert.Empty(claim.Examples[1].Rows);
    }

    [Theory]
    [InlineData("When <a>--<b>", "when a - -b  then c")]
    [InlineData("When <a> -- f(<b>)", "when a ── f(b)  then c")]
    public void An_outline_step_splits_on_the_arrows_as_written_not_as_blanked(string when, string meaning)
    {
        var feature = $"Feature: f\n  Scenario Outline: s\n    {when}\n    Then <c>\n    Examples:\n      | a | b | c |\n      | 1 | 2 | 3 |\n";

        Assert.Equal(meaning, Meaning.Of(Assert.Single(Claims(feature))));
    }

    [Fact]
    public void An_escaped_cell_keeps_its_value_and_spans_its_raw_text()
    {
        const string Feature =
            "Feature: f\n  Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a |\n      | \"x\\|y\" |\n      | r\"p\\\\q\\r\" |\n";

        var rows = Assert.Single(Claims(Feature)).Examples[0].Rows;

        Assert.Equal(
            ["\"x|y\" 7:9 \"x\\|y\"", "r\"p\\q\\r\" 8:9 r\"p\\\\q\\r\""],
            rows.Select(row => $"{row[0].Text} {row[0].Position} {Feature[row[0].Span.Start..row[0].Span.End]}"));
    }

    [Fact]
    public void A_feature_with_no_scenarios_has_no_claims()
    {
        var result = ScenarioParser.Parse("Feature: f\n", TestContext.Current.CancellationToken);

        Assert.Equal((0, 0), (result.Claims.Count, result.Diagnostics.Count));
        Assert.Empty(ScenarioParser.Parse("# nothing\n", TestContext.Current.CancellationToken).Claims);
    }

    [Fact]
    public void Gherkin_errors_keep_the_document()
    {
        var result = ScenarioParser.Parse("Feature: f\n  Scenario: s\n    When f()\n  | a |\n  | b | c |\n", TestContext.Current.CancellationToken);

        Assert.Equal(("s", "PM0612"), (Assert.IsType<Scenario>(Assert.Single(result.Document.Feature!.Children)).Name, Assert.Single(result.Diagnostics).Code));
        Assert.Empty(result.Claims);
    }

    [Fact]
    public void A_cancelled_read_stops()
    {
        using var cancel = new CancellationTokenSource();
        const string Feature = "Feature: f\n  Scenario: s\n    When f()\n    Then 1\n";

        _ = Assert.Single(ScenarioParser.Parse(Feature, cancel.Token).Claims);
        cancel.Cancel();
        _ = Assert.Throws<OperationCanceledException>(() => ScenarioParser.Parse(Feature, cancel.Token));
    }

    [Fact]
    public void Text_is_required() =>
        Assert.Throws<ArgumentNullException>(() => ScenarioParser.Parse(null!, TestContext.Current.CancellationToken));

    internal static IReadOnlyList<Claim> Claims(string feature)
    {
        var result = ScenarioParser.Parse(feature, TestContext.Current.CancellationToken);
        Assert.Empty(result.Diagnostics);
        return result.Claims;
    }
}
