using Xunit;

namespace Proofmark.Scenarios.Tests.Scenarios;

/// <summary>Step text and cells parse as expressions, and their errors point at the column in the .feature text.</summary>
public sealed class StepExpressions
{
    [Fact]
    public void Each_step_is_an_expression_at_its_place_in_the_file()
    {
        const string Feature = "Feature: f\n  Scenario: s\n    Given g(1) == 2\n    When \"💳\" ── pay(c)\n    Then Ok(1)\n";

        var claim = Assert.Single(ClaimRecord.Claims(Feature));

        var given = claim.Given[0].Text;
        Assert.Equal(("g(1) == 2", "3:11", "g(1) == 2"), (given.Text, given.Position.ToString(), given.Expression!.ToString()));
        Assert.Equal(given.Text, Feature[given.Span.Start..given.Span.End]);
        var operation = claim.When.Operation;
        Assert.Equal(("pay(c)", "4:18"), (operation.Text, operation.Position.ToString()));
        Assert.Equal(operation.Text, Feature[operation.Span.Start..operation.Span.End]);
    }

    [Theory]
    [InlineData("Given g(1) ==", "3:18", "PM0103 expected a value after '==', but the expression ended")]
    [InlineData("When f(1 +)", "3:15", "PM0103 expected a value after '+', but found ')'")]
    [InlineData("Then Ok(1", "3:12", "PM0104 '(' at 4:12 is never closed; expected ')'")]
    public void A_step_error_points_at_its_column_in_the_file(string step, string at, string message)
    {
        var steps = new Dictionary<char, string> { ['G'] = step + "\n    When f()\n    Then 1", ['W'] = step + "\n    Then 1", ['T'] = "When f()\n    " + step };
        var text = "Feature: f\n  Scenario: s\n    " + steps[step[0]] + "\n";
        if (step[0] == 'T')
        {
            at = "4" + at[1..];
        }

        var error = Assert.Single(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Diagnostics);

        Assert.Equal((at, message), (error.Position.ToString(), error.ToString()));
    }

    [Fact]
    public void An_examples_cell_error_points_at_the_cell()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a   |\n      | 1 + |\n      |     |\n";

        var errors = ScenarioParser.Parse(Feature, TestContext.Current.CancellationToken).Diagnostics;

        Assert.Equal(
            ["7:12 PM0103 expected a value after '+', but the expression ended", "8:13 PM0103 expected a value, but the expression ended"],
            errors.Select(error => $"{error.Position} {error}"));
    }

    [Fact]
    public void A_placeholder_reads_as_its_column_and_keeps_its_text()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n    Given a < <b> && x.b > 0 && a < 1 && c < d > e && c <d > e && c < d> e && c < d\n    When f(<b>)\n    Then <b>>1\n    Examples:\n      | b |\n      | 2 |\n";

        var claim = Assert.Single(ClaimRecord.Claims(Feature));

        Assert.Equal(
            ["a < <b> && x.b > 0 && a < 1 && c < d > e && c <d > e && c < d> e && c < d ⇒ a < b && x.b > 0 && a < 1 && c < d > e && c < d > e && c < d > e && c < d", "f(<b>) ⇒ f(b)", "<b>>1 ⇒ b > 1"],
            new[] { claim.Given[0].Text, claim.When.Operation, claim.Then[0].Text }.Select(text => $"{text.Text} ⇒ {text.Expression}"));
    }

    [Fact]
    public void Lambda_parameters_and_named_slots_are_not_columns()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n    When a: <a> ── Map(a => a + 1, (b, a) => a)\n    Then <a>\n    Examples:\n      | a |\n      | 1 |\n";

        var claim = Assert.Single(ClaimRecord.Claims(Feature));

        Assert.Equal("a", claim.When.Inputs[0].Name!.Text);
    }

    [Fact]
    public void Steps_and_cells_take_named_arguments_and_zero_argument_lambdas()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n" +
            "    Given _store.Has(name: <n>) == true\n    When NewPet(name: <n>, tags: [])\n    Then Ok(Pet(name: <n>))\n" +
            "    And Map(() => Ok)\n    Examples:\n      | n |\n      | Named(first: \"Rex\") |\n";

        var claim = Assert.Single(ClaimRecord.Claims(Feature));

        Assert.Equal(
            ["_store.Has(name: n) == true", "NewPet(name: n, tags: [])", "Ok(Pet(name: n))", "Map(() => Ok)", "Named(first: \"Rex\")"],
            new[] { claim.Given[0].Text, claim.When.Operation, claim.Then[0].Text, claim.Then[1].Text, claim.Examples[0].Rows[0][0] }
                .Select(text => text.Expression!.ToString()));
    }

    [Fact]
    public void A_named_argument_label_is_not_a_column()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n    When NewPet(name: <name>)\n    Then Ok\n    Examples:\n      | name |\n      | \"Rex\" |\n";

        Assert.Equal("NewPet(name: name)", Assert.Single(ClaimRecord.Claims(Feature)).When.Operation.Expression!.ToString());
    }

    [Fact]
    public void A_name_a_lambda_or_macro_binds_is_not_a_column_inside_it()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n" +
            "    When f([1].map(x, [x]), g(x => (x + {1: x}[1])), [1].all(x, x > 0), [[1]].exists(x, x.exists(y, y == x[0])))\n" +
            "    Then <x>\n    Examples:\n      | x |\n      | 1 |\n";

        var claim = Assert.Single(ClaimRecord.Claims(Feature));

        Assert.Equal("x", claim.Then[0].Text.Expression!.ToString());
    }

    [Theory]
    [InlineData("When f(<a>)\n    Then a) => 1", "PM0105")]
    [InlineData("When f(<a>)\n    Then 1 => a", "PM0105, PM0631")]
    [InlineData("When f(<a>)\n    Then g(a:", "PM0103")]
    public void Odd_lambdas_in_an_outline_are_read_without_guessing(string steps, string code)
    {
        var result = ScenarioParser.Parse($"Feature: f\n  Scenario Outline: s\n    {steps}\n    Examples:\n      | a |\n      | 1 |\n", TestContext.Current.CancellationToken);

        Assert.Equal(code, string.Join(", ", result.Diagnostics.Select(d => d.Code)));
    }

    [Theory]
    [InlineData("y.size(a)")]
    [InlineData("y.map + a")]
    [InlineData("y.map(1, a)")]
    [InlineData("y.map(a)")]
    [InlineData("y.[a]")]
    public void Only_a_macro_variable_binds_a_name(string then)
    {
        var result = ScenarioParser.Parse($"Feature: f\n  Scenario Outline: s\n    When f(<a>)\n    Then {then}\n    Examples:\n      | a |\n      | 1 |\n", TestContext.Current.CancellationToken);

        Assert.Contains("PM0631 'a' names an Examples column; write <a> for the column, or rename the column", result.Diagnostics.Select(d => d.ToString()));
    }

    [Theory]
    [InlineData("When [1] ── [1].transformList(i, x, x + 1)\n    Then 1", "x", "1")]
    [InlineData("When {} ── {}.transformMap(k, v, v)\n    Then 1", "k | v", "1 | 2")]
    [InlineData("When {} ── {}.existsOne(k, v, true)\n    Then true", "k | v", "1 | 2")]
    [InlineData("When {} ── {}.all(k, v, true)\n    Then true", "k | v", "1 | 2")]
    [InlineData("When {} ── {}.exists(k, v, true)\n    Then true", "k | v", "1 | 2")]
    [InlineData("When [true] ── [true].all(x, x)\n    Then true", "x", "1")]
    [InlineData("When optional.of(1) ── optional.of(1).optMap(v, v + 1)\n    Then 1", "v", "1")]
    [InlineData("When optional.of(1) ── optional.of(1).optFlatMap(v, optional.of(v))\n    Then 1", "v", "1")]
    [InlineData("When m ── m.?x\n    Then 1", "x", "1")]
    public void New_macro_variables_and_optional_fields_are_not_columns(string steps, string columns, string cells)
    {
        var text = $"Feature: f\n  Scenario Outline: s\n    {steps}\n    Examples:\n      | {columns} |\n      | {cells} |\n";

        var result = ScenarioParser.Parse(text, TestContext.Current.CancellationToken);

        Assert.Empty(result.Diagnostics);
        _ = Assert.Single(result.Claims);
    }

    [Fact]
    public void A_two_variable_macro_needs_a_name_as_its_second_variable()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n    When [1] ── [1].transformList(x, 1)\n    Then 1\n    Examples:\n      | a |\n      | 1 |\n";

        var result = ScenarioParser.Parse(Feature, TestContext.Current.CancellationToken);

        Assert.Equal(["PM0401"], result.Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public void A_question_mark_outside_a_field_does_not_hide_a_column()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n    When f([?x])\n    Then 1\n    Examples:\n      | x |\n      | 1 |\n";

        var error = Assert.Single(ScenarioParser.Parse(Feature, TestContext.Current.CancellationToken).Diagnostics);

        Assert.Equal("PM0631 'x' names an Examples column; write <x> for the column, or rename the column", error.ToString());
    }

    [Fact]
    public void Outside_an_outline_angle_brackets_are_comparisons()
    {
        var claim = Assert.Single(ClaimRecord.Claims("Feature: f\n  Scenario: s\n    When f()\n    Then a<b>c\n"));

        Assert.Equal("a < b > c", claim.Then[0].Text.Expression!.ToString());
    }
}
