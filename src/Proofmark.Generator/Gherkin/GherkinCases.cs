using Proofmark.Expressions;
using Proofmark.Generator.Emit;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.Gherkin;

/// <summary>
/// Puts a planned Gherkin test through the emitter seam. The plan gives the name, display name, traits and where
/// each row is written; the step translator gives the body and each row's typed arguments.
/// <code>
/// Scenario: Pay                   ──▶ TestCase("Pay", "Checkout › Pay", traits, body, Checkout.feature(2,3))
/// Scenario Outline: Pay + 2 rows  ──▶ TestCase(…) { Parameters = [answer], Rows = [row 1, row 2] }
/// </code>
/// </summary>
internal static class GherkinCases
{
    /// <summary>The test case for a planned test.</summary>
    /// <param name="test">The planned test.</param>
    /// <param name="path">The feature's file, as the compiler names it.</param>
    /// <param name="body">The C# statements that run the test's steps.</param>
    /// <param name="parameters">The theory's parameters, one per Examples column; empty for a Scenario.</param>
    /// <param name="arguments">Each row's typed C# arguments, one per parameter.</param>
    internal static TestCase Case(
        GherkinTest test,
        string path,
        string body,
        EquatableArray<TestParameter> parameters,
        Func<GherkinRow, EquatableArray<string>> arguments) =>
        new(test.MethodName, test.DisplayName, EquatableArray.From(test.Traits), body, Spot(path, test.Location))
        {
            Parameters = parameters,
            Rows = EquatableArray.From(test.Rows.Select(row =>
                new TestRow(row.DisplayName, arguments(row), Spot(path, row.Row.Location)) { Traits = EquatableArray.From(row.Traits) })),
        };

    /// <summary>
    /// A location in a feature as a source spot.
    /// <para><c>("Checkout.feature", 2:3) ──▶ Checkout.feature(2,3)</c></para>
    /// </summary>
    internal static SourceSpot Spot(string path, Position location) => new(path, location.Line, location.Column);
}
