using Proofmark.Expressions;
using Proofmark.Generator.Emit;
using Proofmark.Scenarios.Gherkin;

namespace Proofmark.Generator.Gherkin;

/// <summary>
/// One test a feature yields: a Scenario is a single test, and a Scenario Outline is a theory with a row per Examples
/// row. Its steps run Background first (the feature's, then its rule's), then the scenario's own.
/// </summary>
/// <param name="methodName">The C# method name, unique in the feature's class.</param>
/// <param name="displayName">What the test explorer shows: feature › rule › scenario.</param>
/// <param name="traits">The traits of the feature's, rule's and scenario's tags.</param>
/// <param name="location">Where the scenario is written.</param>
/// <param name="steps">Every step the test runs, in order.</param>
/// <param name="rows">The theory's rows; empty for a Scenario.</param>
/// <param name="isOutline">Whether the scenario has Examples, so that it runs once per row.</param>
internal sealed class GherkinTest(
    string methodName,
    string displayName,
    IReadOnlyList<TestTrait> traits,
    Position location,
    IReadOnlyList<Step> steps,
    IReadOnlyList<GherkinRow> rows,
    bool isOutline)
{
    /// <summary>The C# method name, unique in the feature's class.</summary>
    internal string MethodName { get; } = methodName;

    /// <summary>What the test explorer shows: feature › rule › scenario.</summary>
    internal string DisplayName { get; } = displayName;

    /// <summary>The traits of the feature's, rule's and scenario's tags.</summary>
    internal IReadOnlyList<TestTrait> Traits { get; } = traits;

    /// <summary>Where the scenario is written.</summary>
    internal Position Location { get; } = location;

    /// <summary>Every step the test runs, in order: Background steps, then the scenario's.</summary>
    internal IReadOnlyList<Step> Steps { get; } = steps;

    /// <summary>The theory's rows; empty for a Scenario, and for an Outline whose Examples have no rows.</summary>
    internal IReadOnlyList<GherkinRow> Rows { get; } = rows;

    /// <summary>Whether the scenario has Examples, so that it runs once per row.</summary>
    internal bool IsOutline { get; } = isOutline;
}

/// <summary>One Examples row of an Outline, as a theory row.</summary>
/// <param name="displayName">What the test explorer shows for the row.</param>
/// <param name="number">The row's number within its Examples block, from 1.</param>
/// <param name="columns">The Examples header's column names.</param>
/// <param name="row">The row, with each cell's location.</param>
/// <param name="traits">The traits of the Examples block's own tags, beyond those on the test.</param>
internal sealed class GherkinRow(string displayName, int number, IReadOnlyList<string> columns, TableRow row, IReadOnlyList<TestTrait> traits)
{
    /// <summary>What the test explorer shows for the row.</summary>
    internal string DisplayName { get; } = displayName;

    /// <summary>The row's number within its Examples block, from 1.</summary>
    internal int Number { get; } = number;

    /// <summary>The Examples header's column names.</summary>
    internal IReadOnlyList<string> Columns { get; } = columns;

    /// <summary>The row, with each cell's location.</summary>
    internal TableRow Row { get; } = row;

    /// <summary>The traits of the Examples block's own tags, beyond those on the test.</summary>
    internal IReadOnlyList<TestTrait> Traits { get; } = traits;
}

/// <summary>
/// Lays a feature out as tests. Structure only: what each step means is the claim record's business.
/// <code>
/// Feature: Checkout / Scenario: Pay                         ──▶ [Pay "Checkout › Pay"]
/// Feature: Checkout / Rule: Refunds / Scenario: Pay         ──▶ [Pay "Checkout › Refunds › Pay"]
/// Scenario Outline: Pay / Examples: | a | / | 1 | / | 2 |   ──▶ [Pay with rows 1 and 2]
/// Scenario: Pay / Scenario: Pay                             ──▶ [Pay, Pay_2]
/// </code>
/// </summary>
internal static class GherkinPlan
{
    /// <summary>
    /// The tests of a feature, in source order. Method names avoid the feature's class name and what the class
    /// inherits from <see cref="object" />.
    /// </summary>
    /// <param name="feature">The parsed feature.</param>
    internal static IReadOnlyList<GherkinTest> Tests(Feature feature)
    {
        var className = GherkinNames.ClassName(feature.Name, feature.Location.Line);
        var drafts = new List<Draft>();
        Collect(feature.Children, feature.Name, string.Empty, [], [feature.Tags], drafts);

        var names = GherkinNames.Unique([.. drafts.Select(d => GherkinNames.MethodName(d.Scenario.Name, d.Scenario.Location.Line))], [className, .. GherkinNames.ObjectMembers]);
        var tests = new List<GherkinTest>(drafts.Count);
        for (var i = 0; i < drafts.Count; i++)
        {
            tests.Add(Test(drafts[i], names[i]));
        }

        return tests;
    }

    private static void Collect(
        IReadOnlyList<IFeatureChild> children,
        string featureName,
        string ruleName,
        IReadOnlyList<Step> background,
        IReadOnlyList<IReadOnlyList<Tag>> tags,
        List<Draft> drafts)
    {
        var steps = background;
        foreach (var child in children)
        {
            switch (child)
            {
                case Background b:
                    steps = [.. background, .. b.Steps];
                    break;
                case Rule rule:
                    Collect(rule.Children, featureName, rule.Name, steps, [.. tags, rule.Tags], drafts);
                    break;
                default:
                    var scenario = (Scenario)child;
                    drafts.Add(new Draft(GherkinNames.DisplayName(featureName, ruleName, scenario.Name), scenario, steps, [.. tags, scenario.Tags]));
                    break;
            }
        }
    }

    private static GherkinTest Test(Draft draft, string methodName)
    {
        var scenario = draft.Scenario;
        var traits = GherkinTraits.FromTags([.. draft.Tags.Select(Names)]);
        var rows = new List<GherkinRow>();
        foreach (var examples in scenario.Examples)
        {
            var columns = examples.TableHeader is { } header ? header.Cells.Select(c => c.Value).ToList() : [];
            var own = GherkinTraits.FromTags(Names(examples.Tags)).Where(t => !traits.Contains(t)).ToList();
            var number = 0;
            foreach (var row in examples.TableBody)
            {
                number++;
                var display = GherkinExamples.RowDisplayName(draft.DisplayName, number, columns, [.. row.Cells.Select(c => c.Value)]);
                rows.Add(new GherkinRow(display, number, columns, row, own));
            }
        }

        return new GherkinTest(
            methodName,
            draft.DisplayName,
            traits,
            scenario.Location,
            [.. draft.Background, .. scenario.Steps],
            rows,
            scenario.Examples.Count > 0);
    }

    private static IEnumerable<string> Names(IReadOnlyList<Tag> tags) => tags.Select(t => t.Name);

    private sealed class Draft(string displayName, Scenario scenario, IReadOnlyList<Step> background, IReadOnlyList<IReadOnlyList<Tag>> tags)
    {
        public string DisplayName { get; } = displayName;

        public Scenario Scenario { get; } = scenario;

        public IReadOnlyList<Step> Background { get; } = background;

        public IReadOnlyList<IReadOnlyList<Tag>> Tags { get; } = tags;
    }
}
