using Proofmark.Expressions;
using Proofmark.Generator.Emit;
using Proofmark.Generator.Model;
using Proofmark.Scenarios;

namespace Proofmark.Generator.Gherkin;

/// <summary>
/// Puts a planned Gherkin test through the emitter seam. The plan gives the name, display name, traits and where
/// each row is written; the step translator gives each step's C# and each row's typed arguments. Every step becomes
/// its own statement at the spot it was written, Background Givens included, so a failure points at the step.
/// <code>
/// Scenario: Pay                   ──▶ TestCase("Pay", "Checkout › Pay", traits, [given, when, then], Checkout.feature(2,3))
/// Scenario Outline: Pay + 2 rows  ──▶ TestCase(…) { Parameters = [answer], Rows = [row 1, row 2] }
/// </code>
/// </summary>
internal static class GherkinCases
{
    /// <summary>The test case for a planned test.</summary>
    /// <param name="test">The planned test.</param>
    /// <param name="spot">Where a position in the feature's text was written: <see cref="Spot"/> for a feature file,
    /// <see cref="DocGherkin.Spot"/> for a doc block.</param>
    /// <param name="step">The C# for one step, given its text: each Given's, the When's operation, each Then's.</param>
    /// <param name="parameters">The theory's parameters, one per Examples column; empty for a Scenario.</param>
    /// <param name="arguments">Each row's typed C# arguments, one per parameter.</param>
    internal static TestCase Case(
        GherkinTest test,
        Func<Position, SourceSpot> spot,
        Func<ClaimText, string> step,
        EquatableArray<TestParameter> parameters,
        Func<GherkinRow, EquatableArray<string>> arguments)
    {
        var claim = test.Claim;
        var steps = claim.Given.Select(g => g.Text).Append(claim.When.Operation).Concat(claim.Then.Select(t => t.Text));
        return new(test.MethodName, test.DisplayName, EquatableArray.From(test.Traits), EquatableArray.From(steps.Select(s => new TestStatement(step(s), spot(s.Position)))), spot(test.Location))
        {
            Parameters = parameters,
            Rows = EquatableArray.From(test.Rows.Select(row =>
                new TestRow(row.DisplayName, arguments(row), spot(row.Location)) { Traits = EquatableArray.From(row.Traits) })),
        };
    }

    /// <summary>
    /// A location in a feature as a source spot.
    /// <para><c>("Checkout.feature", 2:3) ──▶ Checkout.feature(2,3)</c></para>
    /// </summary>
    internal static SourceSpot Spot(string path, Position location) => new(path, location.Line, location.Column);
}
