using CsCheck;
using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Model;

/// <summary>Errors are values: no public entry point throws, whatever text it is given (a CsCheck law).</summary>
public sealed class NoThrow
{
    private static readonly Gen<string> Text = Gen.OneOf(
            Gen.Const("──"), Gen.Const("──▶"), Gen.Const("─"), Gen.Const("▶"), Gen.Const("    "), Gen.Const(" "), Gen.Const(" "),
            Gen.Const("\n"), Gen.Const("\r\n"), Gen.Const("\t"), Gen.Const("("), Gen.Const(")"), Gen.Const("["), Gen.Const("]"),
            Gen.Const("{"), Gen.Const("}"), Gen.Const("\""), Gen.Const("'"), Gen.Const("\"\"\""), Gen.Const("|"), Gen.Const("\\"),
            Gen.Const("#"), Gen.Const("@"), Gen.Const(","), Gen.Const(":"), Gen.Const("="), Gen.Const("<"), Gen.Const(">"),
            Gen.Const("given"), Gen.Const("throws"), Gen.Const("runs"), Gen.Const("not called"), Gen.Const("await"), Gen.Const("x"),
            Gen.Const("f()"), Gen.Const("1"), Gen.Const("Feature:"), Gen.Const("Scenario:"), Gen.Const("Scenario Outline:"),
            Gen.Const("Examples:"), Gen.Const("Background:"), Gen.Const("Rule:"), Gen.Const("Given "), Gen.Const("When "),
            Gen.Const("Then "), Gen.Const("And "), Gen.Const("* "), Gen.Const("💳"))
        .Array[0, 24]
        .Select(static parts => string.Concat(parts));

    [Fact]
    public void No_entry_point_throws_for_any_text() => Text.Sample(static text =>
    {
        var line = ClaimParser.ParseLine(text, new Position(2, 3));
        _ = line.Diagnostics.Select(static d => d.Render()).ToList();
        var block = ClaimParser.ParseBlock(text, new Position(2, 3), TestContext.Current.CancellationToken);
        _ = GherkinParser.Parse(text, TestContext.Current.CancellationToken);
        var steps = text.Replace("\n", "\n    ", StringComparison.Ordinal);
        var claims = block.Claims
            .Concat(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Claims)
            .Concat(ScenarioParser.Parse($"Feature: f\n  Scenario Outline: s\n    {steps}\n    Examples:\n      | x |\n      | 1 |\n", TestContext.Current.CancellationToken).Claims)
            .Concat(ScenarioParser.Parse($"Feature: f\n  Background:\n    {steps}\n  Scenario: s\n    When f()\n    Then 1\n", TestContext.Current.CancellationToken).Claims);
        foreach (var claim in claims)
        {
            _ = ClaimPrinter.TryPrintLine(claim, out _);
            _ = ClaimPrinter.TryPrintScenario(claim, out _);
        }
    }, iter: 2000);
}
