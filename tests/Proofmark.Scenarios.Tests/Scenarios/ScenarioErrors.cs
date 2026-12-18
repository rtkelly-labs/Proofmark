using Xunit;

namespace Proofmark.Scenarios.Tests.Scenarios;

/// <summary>Scenarios Proofmark refuses, each with its whole message and the place in the file it points at.</summary>
public sealed class ScenarioErrors
{
    [Theory]
    [InlineData(
        "When f()\nWhen g()\nThen 1",
        "4:5 4-12",
        "PM0601 a scenario has one call under test; move setup calls into Given")]
    [InlineData(
        "When f()\nAnd g()\nThen 1",
        "4:5 4-11",
        "PM0601 a scenario has one call under test; move setup calls into Given")]
    [InlineData(
        "When f()\nWhen g(\nThen 1",
        "4:5 4-11",
        "PM0601 a scenario has one call under test; move setup calls into Given")]
    [InlineData(
        "When f()\nGiven a(\nThen 1",
        "4:5 4-12",
        "PM0606 a Given can't come after the When; a scenario reads Given, When, Then")]
    [InlineData(
        "Given the card is declined\nWhen f()\nThen 1",
        "3:11 0-20",
        "PM0602 'the card is declined' is not an expression; Proofmark steps are expressions, e.g. _payments.Charge(card, amount) == Err(Declined)")]
    [InlineData(
        "When f() --> 1\nThen 1",
        "3:14 4-7",
        "PM0626 a When has no outcome; move '-->' and what follows into a Then step")]
    [InlineData(
        "Given a() == 1",
        "2:3 2-10",
        "PM0604 the scenario has no When; a scenario has one call under test, e.g. When cart, card -- _orders.Place(cart, card)")]
    [InlineData(
        "When f()",
        "2:3 2-10",
        "PM0605 the scenario has no Then; say what the call gives, e.g. Then Ok(1)")]
    [InlineData(
        "When f()\nGiven a() == 1\nThen 1",
        "4:5 4-18",
        "PM0606 a Given can't come after the When; a scenario reads Given, When, Then")]
    [InlineData(
        "When f()\nThen 1\nWhen g()",
        "5:5 4-12",
        "PM0601 a scenario has one call under test; move setup calls into Given")]
    [InlineData(
        "Then 1\nWhen f()",
        "4:5 4-12",
        "PM0606 a When can't come after the Then; a scenario reads Given, When, Then")]
    [InlineData(
        "And a() == 1\nWhen f()\nThen 1",
        "3:5 4-7",
        "PM0607 'And' continues the step before it, but there is none; start with Given, When or Then")]
    [InlineData(
        "* f()\nThen 1",
        "3:5 4-5",
        "PM0607 '*' continues the step before it, but there is none; start with Given, When or Then")]
    [InlineData(
        "When f()\n  | a |\nThen 1",
        "4:7 6-7",
        "PM0609 a step's data table or doc string means nothing to Proofmark; put the value in the step, or use Examples")]
    [InlineData(
        "When f()\nThen 1\n  \"\"\"\n  x\n  \"\"\"",
        "5:7 6-7",
        "PM0609 a step's data table or doc string means nothing to Proofmark; put the value in the step, or use Examples")]
    [InlineData(
        "When f()\nThen ",
        "4:5 4-9",
        "PM0627 the step is empty; write an expression after 'Then'")]
    [InlineData(
        "When f() ──▶ 1\nThen 1",
        "3:14 4-7",
        "PM0626 a When has no outcome; move '-->' and what follows into a Then step")]
    [InlineData(
        "When a ── b ── f()\nThen 1",
        "3:17 7-9",
        "PM0620 a claim has one call under test, but this one has 2 '--'; chain the calls in one operation, or move setup into a given")]
    [InlineData(
        "When a ──\nThen 1",
        "3:12 2-4",
        "PM0621 the claim has no operation; write inputs -- operation --> expected")]
    [InlineData(
        "Given f() ──▶\nWhen f()\nThen 1",
        "3:15 4-7",
        "PM0625 a prior call needs a call and its outcome, e.g. given createPet(pet) --> Created")]
    [InlineData(
        "When await f(1)\nThen 1",
        "3:10 0-5",
        "PM0511 Proofmark has no async: tasks are awaited for you; write f(1)")]
    public void A_refused_scenario_says_why_and_where(string steps, string at, string message)
    {
        var text = "Feature: f\n  Scenario: s\n    " + steps.Replace("\n", "\n    ", StringComparison.Ordinal) + "\n";

        var result = ScenarioParser.Parse(text, TestContext.Current.CancellationToken);

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal((at, message), ($"{error.Position} {error.Span.Start}-{error.Span.End}", error.ToString()));
        Assert.Empty(result.Claims);
    }

    [Theory]
    [InlineData(
        "Background:\n    When f()\n  Scenario: s\n    When f()\n    Then 1",
        "3:5 4-12",
        "PM0608 a Background holds Given steps only; move 'When f()' into a scenario")]
    [InlineData(
        "Background:\n    Given a() ──▶\n  Scenario: s\n    When f()\n    Then 1",
        "3:15 4-7",
        "PM0625 a prior call needs a call and its outcome, e.g. given createPet(pet) --> Created")]
    [InlineData(
        "Background:\n    Given a() == 1\n    And f()\n    Then 1\n  Scenario: s\n    When f()\n    Then 1",
        "5:5 4-10",
        "PM0608 a Background holds Given steps only; move 'Then 1' into a scenario")]
    [InlineData(
        "Scenario Outline: s\n    When Answer(<step>)\n    Then <result>\n    Examples:\n      | answer | result |\n      | 1      | 2      |",
        "3:17 16-22",
        "PM0603 '<step>' has no Examples column; the columns are: answer, result")]
    [InlineData(
        "Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:",
        "3:12 11-14",
        "PM0603 '<a>' has no Examples column; the columns are: none")]
    [InlineData(
        "Background:\n    Given (d = a() == 1)\n    And (d = a() == 2)\n  Scenario: s\n    When f()\n    Then 1",
        "4:10 59-60",
        "PM0628 'd' is already defined at 3:12; give each definition its own name")]
    [InlineData(
        "Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a | the result |\n      | 1 | 2 |",
        "6:13 12-22",
        "PM0630 'the result' is not a name; an Examples column is a name, e.g. answer")]
    [InlineData(
        "Scenario Outline: s\n    When f(<a>, a)\n    Then x.a\n    Examples:\n      | a |\n      | 1 |",
        "3:17 16-17",
        "PM0631 'a' names an Examples column; write <a> for the column, or rename the column")]
    [InlineData(
        "Scenario Outline: s\n    When f(x => x, x)\n    Then 1\n    Examples:\n      | x |\n      | 1 |",
        "3:20 19-20",
        "PM0631 'x' names an Examples column; write <x> for the column, or rename the column")]
    [InlineData(
        "Scenario Outline: s\n    When x.map(x, x)\n    Then 1\n    Examples:\n      | x |\n      | [1] |",
        "3:10 9-10",
        "PM0631 'x' names an Examples column; write <x> for the column, or rename the column")]
    [InlineData(
        "Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a |\n      | \"x\\|y\" + |",
        "7:17 16-16",
        "PM0103 expected a value after '+', but the expression ended")]
    [InlineData(
        "Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a |\n      | 1 +\\n2 + |",
        "7:17 16-16",
        "PM0103 expected a value after '+', but the expression ended")]
    public void A_refused_feature_says_why_and_where(string body, string at, string message)
    {
        var result = ScenarioParser.Parse("Feature: f\n  " + body + "\n", TestContext.Current.CancellationToken);

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal((at, message), ($"{error.Position} {error.Span.Start}-{error.Span.End}", error.ToString()));
        Assert.Empty(result.Claims);
    }

    [Fact]
    public void An_error_in_an_escaped_cell_points_into_the_raw_row()
    {
        var text = "Feature: f\n  Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a |\n      | \"x\\|y\" + |\n";

        var error = Assert.Single(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Diagnostics);

        Assert.Equal(
            "error PM0103 at 7:17\n      | \"x\\|y\" + |\n                ^ expected a value after '+', but the expression ended",
            error.Render());
    }

    [Fact]
    public void An_unclosed_bracket_in_an_escaped_cell_names_its_raw_opener()
    {
        var text = "Feature: f\n  Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a |\n      | \"x\\|y\" + f(1 |\n";

        var error = Assert.Single(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Diagnostics);

        Assert.Equal(
            ("7:19", "7:19", "PM0104 '(' at 7:19 is never closed; expected ')'"),
            (error.Related.ToString(), error.Position.ToString(), error.ToString()));
        Assert.Equal("'(' at row 7:19 is never closed; expected ')'", error.MessageWith(p => $"row {p}"));
    }

    /// <summary>Found by fuzzing: an escape in a cell moved the caret, and <c>\n</c> pushed it past the end of the file (slice 2 fixed it too).</summary>
    [Theory]
    [InlineData(@"| a \|\| @ |", "7:16")]
    [InlineData(@"| x\n@ |", "7:12")]
    [InlineData(@"| ""a\|b"" @ |", "7:16")]
    [InlineData(@"| ""\\\\"" @ |", "7:16")]
    [InlineData(@"| ""\t\\\\"" @ |", "7:18")]
    [InlineData(@"| x @ |", "7:11")]
    public void An_error_in_an_escaped_cell_points_at_the_row(string row, string at)
    {
        var text = $"Feature: f\n  Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a |\n      {row}";

        var error = Assert.Single(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Diagnostics);

        var caret = new string(' ', 6 + row.IndexOf('@', StringComparison.Ordinal));
        Assert.Equal($"error PM0101 at {at}\n      {row}\n{caret}^ '@' can't appear in an expression", error.Render());
    }

    [Fact]
    public void A_long_column_list_shows_ten_names_then_a_count()
    {
        var columns = string.Join(" | ", Enumerable.Range(1, 12).Select(i => $"c{i}"));
        var cells = string.Join(" | ", Enumerable.Range(1, 12).Select(i => $"{i}"));
        var text = $"Feature: f\n  Scenario Outline: s\n    When f(<x>)\n    Then 1\n    Examples:\n      | {columns} |\n      | {cells} |\n";

        var error = Assert.Single(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Diagnostics);

        Assert.Equal("PM0603 '<x>' has no Examples column; the columns are: c1, c2, c3, c4, c5, c6, c7, c8, c9, c10 and 2 more", error.ToString());
    }

    [Theory]
    [InlineData(
        "Scenario: a\n    When f()\n    Then 1\n  Scenario: b\n    When f()\n    Then 1\n    | x |\n    | y | z |\n  Scenario: c\n    When f()\n    Then 1",
        "a c",
        "9:5 PM0612")]
    [InlineData(
        "Scenario: a\n    When f()\n    Then 1\n    stray\n  Scenario: b\n    When f()\n    Then 1",
        "b",
        "5:5 PM0610")]
    [InlineData(
        "Scenario: a\n    When f()\n    Then 1\n  @bad tag\n  Scenario: b\n    When f()\n    Then 1",
        "a",
        "5:3 PM0613")]
    [InlineData(
        "Scenario: a\n    When f()\n    Then 1\n  @t\n    Then 2",
        "",
        "6:5 PM0610, 7:1 PM0611")]
    [InlineData(
        "Scenario Outline: a\n    When f(<x>)\n    Then 1\n    @bad tag\n    Examples:\n      | x |\n      | 1 |\n  Scenario: b\n    When f()\n    Then 1",
        "b",
        "5:5 PM0613")]
    [InlineData(
        "Scenario: a\n    When f()\n    Then 1\n      \"\"\"\n      open",
        "",
        "7:1 PM0611")]
    [InlineData(
        "Background:\n    Given a() == 1\n    | x |\n    | y | z |\n  Scenario: a\n    When f()\n    Then 1\n  Rule: r\n    Scenario: b\n      When f()\n      Then 1",
        "",
        "5:5 PM0612")]
    [InlineData(
        "Rule: r\n    Background:\n      Given a() == 1\n      stray\n    Scenario: a\n      When f()\n      Then 1\n  Rule: s\n    Scenario: b\n      When f()\n      Then 1",
        "b",
        "5:7 PM0610")]
    [InlineData(
        "Background:\n    Given a() ──▶\n  Scenario: a\n    When f()\n    Then \n  Scenario: b\n    When f()\n    Then 1",
        "",
        "3:15 PM0625, 6:5 PM0627")]
    [InlineData(
        "Scenario: a\n    When f()\n    Then 1\n  stray\n  Scenario: b\n    When g(\n    Then 1",
        "",
        "5:3 PM0610, 7:12 PM0103")]
    [InlineData(
        "Scenario: a\n    When f()\n    Then 1\n  Rule: r\n  @t\n  stray",
        "a",
        "7:3 PM0610, 8:1 PM0611")]
    public void An_error_drops_only_the_scenarios_it_touches(string body, string kept, string errors)
    {
        var result = ScenarioParser.Parse("Feature: f\n  " + body + "\n", TestContext.Current.CancellationToken);

        Assert.Equal(kept, string.Join(" ", result.Claims.Select(claim => claim.Origin.Scenario)));
        Assert.Equal(errors, string.Join(", ", result.Diagnostics.Select(error => $"{error.Position} {error.Code}")));
        Assert.NotNull(result.Document.Feature);
    }

    [Theory]
    [InlineData("stray\n", "1:1 PM0610, 5:5 PM0627")]
    [InlineData("# language: en\nstray\n", "2:1 PM0610, 6:5 PM0627")]
    [InlineData("@t\nstray\n", "2:1 PM0610, 6:5 PM0627")]
    [InlineData("# language: fr\n", "1:1 PM0614, 5:5 PM0627")]
    public void Text_before_the_feature_drops_every_scenario_but_is_still_read(string before, string errors)
    {
        var result = ScenarioParser.Parse(before + "Feature: f\n  Scenario: a\n    When f()\n    Then \n  Scenario: b\n    When f()\n    Then 1\n", TestContext.Current.CancellationToken);

        Assert.Equal(errors, string.Join(", ", result.Diagnostics.Select(error => $"{error.Position} {error.Code}")));
        Assert.Empty(result.Claims);
    }

    [Fact]
    public void Ten_columns_are_all_shown()
    {
        var columns = string.Join(" | ", Enumerable.Range(1, 10).Select(i => $"c{i}"));
        var cells = string.Join(" | ", Enumerable.Range(1, 10).Select(i => $"{i}"));
        var text = $"Feature: f\n  Scenario Outline: s\n    When f(<x>)\n    Then 1\n    Examples:\n      | {columns} |\n      | {cells} |\n";

        var error = Assert.Single(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Diagnostics);

        Assert.Equal("PM0603 '<x>' has no Examples column; the columns are: c1, c2, c3, c4, c5, c6, c7, c8, c9, c10", error.ToString());
    }

    [Theory]
    [InlineData("f(<a>, (a, b) => a + b)", "(b>0)", "when f(a, (a, b) => a + b)  then b > 0")]
    [InlineData("f(<a>, a => a)", "1", "when f(a, a => a)  then 1")]
    public void A_lambda_parameter_or_a_comparison_is_not_a_column(string when, string then, string shape)
    {
        var result = ScenarioParser.Parse(
            $"Feature: f\n  Scenario Outline: s\n    When {when}\n    Then {then}\n    Examples:\n      | a |\n      | 1 |\n",
            TestContext.Current.CancellationToken);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(shape, Model.Meaning.Of(Assert.Single(result.Claims)));
    }

    [Fact]
    public void A_refused_scenario_leaves_the_others()
    {
        var result = ScenarioParser.Parse("Feature: f\n  Scenario: a\n    When f()\n  Scenario: b\n    When f()\n    Then 1\n", TestContext.Current.CancellationToken);

        Assert.Equal(("PM0605", "b"), (Assert.Single(result.Diagnostics).Code, Assert.Single(result.Claims).Origin.Scenario));
    }
}
