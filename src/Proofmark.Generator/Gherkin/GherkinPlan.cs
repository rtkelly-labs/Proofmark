using Proofmark.Expressions;
using Proofmark.Generator.Emit;
using Proofmark.Scenarios;
using Proofmark.Scenarios.Gherkin;

namespace Proofmark.Generator.Gherkin;

/// <summary>
/// One test a feature yields: a Scenario is a single test, and a Scenario Outline is a theory with a row per Examples
/// row. What it runs is its <see cref="Claim" />: Background Givens first (the feature's, then its rule's), then the
/// scenario's own, its one When and its Thens.
/// </summary>
/// <param name="methodName">The C# method name, unique in the feature's class.</param>
/// <param name="displayName">What the test explorer shows: feature › rule › scenario.</param>
/// <param name="traits">The traits of the feature's, rule's and scenario's tags.</param>
/// <param name="claim">The scenario's claim.</param>
/// <param name="rows">The theory's rows; empty for a Scenario.</param>
internal sealed class GherkinTest(
    string methodName,
    string displayName,
    IReadOnlyList<TestTrait> traits,
    Claim claim,
    IReadOnlyList<GherkinRow> rows)
{
    /// <summary>The C# method name, unique in the feature's class.</summary>
    internal string MethodName { get; } = methodName;

    /// <summary>What the test explorer shows: feature › rule › scenario.</summary>
    internal string DisplayName { get; } = displayName;

    /// <summary>The traits of the feature's, rule's and scenario's tags.</summary>
    internal IReadOnlyList<TestTrait> Traits { get; } = traits;

    /// <summary>The scenario's claim: what the test runs and checks.</summary>
    internal Claim Claim { get; } = claim;

    /// <summary>Where the scenario is written.</summary>
    internal Position Location => Claim.Origin.Location;

    /// <summary>The theory's rows; empty for a Scenario. A planned Outline always has some.</summary>
    internal IReadOnlyList<GherkinRow> Rows { get; } = rows;

    /// <summary>Whether the scenario has Examples, so that it runs once per row.</summary>
    internal bool IsOutline => Claim.Examples.Count > 0;
}

/// <summary>One Examples row of an Outline, as a theory row.</summary>
/// <param name="displayName">What the test explorer shows for the row.</param>
/// <param name="number">The row's number within its Examples block, from 1.</param>
/// <param name="columns">The Examples header's column names.</param>
/// <param name="cells">The row's cells, each parsed as an expression, with where it is written.</param>
/// <param name="traits">The traits of the Examples block's own tags, beyond those on the test.</param>
internal sealed class GherkinRow(string displayName, int number, IReadOnlyList<string> columns, IReadOnlyList<ClaimText> cells, IReadOnlyList<TestTrait> traits)
{
    /// <summary>What the test explorer shows for the row.</summary>
    internal string DisplayName { get; } = displayName;

    /// <summary>The row's number within its Examples block, from 1.</summary>
    internal int Number { get; } = number;

    /// <summary>The Examples header's column names.</summary>
    internal IReadOnlyList<string> Columns { get; } = columns;

    /// <summary>The row's cells, each parsed as an expression, with where it is written.</summary>
    internal IReadOnlyList<ClaimText> Cells { get; } = cells;

    /// <summary>Where the row is written: its first cell.</summary>
    internal Position Location => Cells[0].Position;

    /// <summary>The traits of the Examples block's own tags, beyond those on the test.</summary>
    internal IReadOnlyList<TestTrait> Traits { get; } = traits;
}

/// <summary>A feature's tests, and what keeps a scenario from becoming one.</summary>
/// <param name="tests">The tests, in source order.</param>
/// <param name="problems">Each scenario left out, with where and why, in source order.</param>
internal sealed class PlannedFeature(IReadOnlyList<GherkinTest> tests, IReadOnlyList<(Position Location, string Message)> problems)
{
    /// <summary>The tests, in source order.</summary>
    internal IReadOnlyList<GherkinTest> Tests { get; } = tests;

    /// <summary>Each scenario left out, with where and why (a <c>PM07xx</c> message), in source order.</summary>
    internal IReadOnlyList<(Position Location, string Message)> Problems { get; } = problems;
}

/// <summary>
/// Lays a feature's claims out as tests: names, display names, traits and theory rows. What each step means is the
/// claim's; this is structure only.
/// <code>
/// Feature: Checkout / Scenario: Pay                         ──▶ [Pay "Checkout › Pay"]
/// Feature: Checkout / Rule: Refunds / Scenario: Pay         ──▶ [Pay "Checkout › Refunds › Pay"]
/// Scenario Outline: Pay / Examples: | a | / | 1 | / | 2 |   ──▶ [Pay with rows 1 and 2]
/// Scenario: Pay / Scenario: Pay                             ──▶ [Pay, Pay_2]
/// Scenario Outline: Pay / Examples: | a |                   ──▶ [], PM0704 at Examples
/// </code>
/// </summary>
internal static class GherkinPlan
{
    /// <summary>
    /// The tests of a feature's claims, in source order. Method names avoid the class's own name and what it
    /// inherits from <see cref="object" />. An Outline whose Examples have no rows would never run, so it is left out
    /// and reported as <c>PM0704</c> at its first <c>Examples:</c>.
    /// </summary>
    /// <param name="claims">The feature's claims, one per scenario.</param>
    /// <param name="className">The class the tests go in.</param>
    internal static PlannedFeature Plan(IReadOnlyList<Claim> claims, string className)
    {
        var names = GherkinNames.Unique(
            [.. claims.Select(c => GherkinNames.MethodName(c.Origin.Scenario ?? string.Empty, c.Location.Line))],
            [className, .. GherkinNames.ObjectMembers]);
        var tests = new List<GherkinTest>();
        var problems = new List<(Position, string)>();
        for (var i = 0; i < claims.Count; i++)
        {
            var test = Test(claims[i], names[i]);
            if (test.IsOutline && test.Rows.Count == 0)
            {
                problems.Add((claims[i].Examples[0].Location, GherkinExamples.NoRows));
            }
            else
            {
                tests.Add(test);
            }
        }

        return new PlannedFeature(tests, problems);
    }

    private static GherkinTest Test(Claim claim, string methodName)
    {
        var origin = claim.Origin;
        var display = GherkinNames.DisplayName(origin.Feature, origin.Rule, origin.Scenario);
        var traits = GherkinTraits.FromTags(Names(origin.FeatureTags), Names(origin.RuleTags), Names(origin.ScenarioTags));
        var rows = new List<GherkinRow>();
        foreach (var examples in claim.Examples)
        {
            var own = GherkinTraits.FromTags(Names(examples.Tags)).Where(t => !traits.Contains(t)).ToList();
            var number = 0;
            foreach (var cells in examples.Rows)
            {
                number++;
                var name = GherkinExamples.RowDisplayName(display, number, examples.Columns, [.. cells.Select(c => c.Text)]);
                rows.Add(new GherkinRow(name, number, examples.Columns, cells, own));
            }
        }

        return new GherkinTest(methodName, display, traits, claim, rows);
    }

    private static IEnumerable<string> Names(IReadOnlyList<Tag> tags) => tags.Select(t => t.Name);
}
