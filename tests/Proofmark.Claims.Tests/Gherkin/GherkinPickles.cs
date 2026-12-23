using Proofmark.Claims.Gherkin;
using Xunit;

namespace Proofmark.Claims.Tests.Gherkin;

/// <summary>
/// What Cucumber runs, from the tree Proofmark reads: every supported <c>testdata/good</c> feature compiles to
/// Cucumber's own pickles, and a feature of expression steps gives the claims those pickles describe. Where a claim
/// departs from its pickle on purpose, a test below says how and why.
/// </summary>
public sealed class GherkinPickles
{
    public static TheoryData<string> Supported() => GherkinGood.Supported();

    [Theory]
    [MemberData(nameof(Supported))]
    public void Gives_Cucumbers_pickles(string file)
    {
        var document = GherkinParser.Parse(CucumberData.Read("good", file), TestContext.Current.CancellationToken).Document;

        Assert.Equal(CucumberPickles.Expected(file), CucumberPickles.Compile(document).Select(CucumberPickles.Message));
    }

    [Fact]
    public void Every_feature_has_its_pickles_vendored() =>
        Assert.All(CucumberData.Features("good"), file => Assert.True(File.Exists(Path.Combine(CucumberData.Folder("good"), file + ".pickles.ndjson")), file));

    [Fact]
    public void A_claim_runs_its_pickles_Backgrounds_and_tags()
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

              @rule @pay
              Rule: Declines
                Background:
                  Given c() == 3

                @slow
                Scenario: inside
                  Given d() == 4
                  When g()
                  Then 2
                  And 3
            """;

        AgreeWithPickles(Feature);
    }

    [Fact]
    public void Each_Examples_row_is_a_pickle_with_its_blocks_tags_and_values()
    {
        const string Feature = """
            Feature: Adding
              Background:
                Given a() == 1

              @sums
              Scenario Outline: adds
                Given g(<a>) == <b>
                When <a> ── Add(<b>)
                Then <sum>
                And <sum> > <a>

                @small
                Examples: small
                  | a | b | sum |
                  | 1 | 2 | 3   |
                  | 2 | 2 | 4   |

                @large @sums
                Examples: large
                  | b   | a   | sum  |
                  | 100 | 900 | 1000 |
            """;

        AgreeWithPickles(Feature);
    }

    /// <summary>Cucumber types <c>*</c> and the conjunctions after it Unknown; a claim needs a kind, so <c>*</c> continues the step before.</summary>
    [Fact]
    public void A_star_continues_the_step_before_where_Cucumber_leaves_it_unknown()
    {
        const string Feature = "Feature: f\n  Scenario: s\n    When f()\n    Then 1\n    * 2\n    And 3\n";

        Assert.Equal(["Action", "Outcome", "Unknown", "Unknown"], Pickles(Feature)[0].Steps.Select(step => step.Type));
        Assert.Equal(["1", "2", "3"], Assert.Single(Claims(Feature)).Then.Select(then => then.Text.Text));
    }

    /// <summary>A named Background Given is a definition: it runs only where a scenario names it.</summary>
    [Fact]
    public void A_named_Background_given_is_a_definition_where_Cucumber_runs_it_first()
    {
        const string Feature = "Feature: f\n  Background:\n    Given (big = Limit() == 100)\n  Scenario: s\n    When f()\n    Then 1\n";

        Assert.Equal("(big = Limit() == 100)", Pickles(Feature)[0].Steps[0].Text);
        Assert.Empty(Assert.Single(Claims(Feature)).Given);
    }

    /// <summary>
    /// An Examples block with a header and no rows gives Cucumber no pickle, silently; the claim keeps the empty block
    /// so the generator can refuse it (PM0704) rather than run nothing.
    /// </summary>
    [Fact]
    public void An_Examples_header_without_rows_is_kept_for_the_generator_to_refuse()
    {
        const string Feature = "Feature: f\n  Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a |\n";

        Assert.Empty(Pickles(Feature));
        Assert.Empty(Assert.Single(Assert.Single(Claims(Feature)).Examples).Rows);
    }

    /// <summary>A scenario with no steps is a pickle with none; a claim has one call under test, so it is refused (PM0604).</summary>
    [Fact]
    public void A_scenario_without_steps_is_refused_where_Cucumber_runs_nothing()
    {
        const string Feature = "Feature: f\n  Background:\n    Given a() == 1\n  Scenario: s\n";

        Assert.Empty(Assert.Single(Pickles(Feature)).Steps);
        var parsed = ScenarioParser.Parse(Feature, TestContext.Current.CancellationToken);
        Assert.Empty(parsed.Claims);
        Assert.StartsWith("PM0604 ", parsed.Diagnostics[0].ToString(), StringComparison.Ordinal);
    }

    /// <summary>Each scenario's claims give its pickles' Givens, Thens, title and tags, in Cucumber's order.</summary>
    private static void AgreeWithPickles(string feature)
    {
        var pickles = Pickles(feature);
        var claims = Claims(feature);
        var expected = pickles.Select(pickle => (
            pickle.Name,
            Givens: string.Join(" & ", pickle.Steps.Where(step => step.Type == "Context").Select(step => step.Text)),
            Thens: string.Join(" & ", pickle.Steps.Where(step => step.Type == "Outcome").Select(step => step.Text)),
            Tags: string.Join(" ", pickle.Tags.Distinct(StringComparer.Ordinal))));
        var actual = claims.SelectMany(claim => Rows(claim).Select(row => (
            claim.Origin.Scenario!,
            Givens: string.Join(" & ", claim.Given.Select(given => row.Replace(given.Text.Text))),
            Thens: string.Join(" & ", claim.Then.Select(then => row.Replace(then.Text.Text))),
            Tags: string.Join(" ", claim.Origin.FeatureTags.Concat(claim.Origin.RuleTags).Concat(claim.Origin.ScenarioTags).Concat(row.Tags)
                .Select(tag => tag.Name).Distinct(StringComparer.Ordinal)))));

        Assert.Equal(expected, actual);
    }

    /// <summary>A claim's runs: itself, or one per Examples row, with that row's values and block tags.</summary>
    private static IEnumerable<Row> Rows(Claim claim) => claim.Examples.Count == 0
        ? [new Row([], [], [])]
        : claim.Examples.SelectMany(block => block.Rows.Select(cells => new Row(block.Columns, [.. cells.Select(cell => cell.Text)], block.Tags)));

    private static IReadOnlyList<Pickle> Pickles(string feature) =>
        CucumberPickles.Compile(GherkinParser.Parse(feature, TestContext.Current.CancellationToken).Document);

    private static IReadOnlyList<Claim> Claims(string feature)
    {
        var parsed = ScenarioParser.Parse(feature, TestContext.Current.CancellationToken);
        Assert.Empty(parsed.Diagnostics);
        return parsed.Claims;
    }

    private sealed record Row(IReadOnlyList<string> Columns, IReadOnlyList<string> Cells, IReadOnlyList<Tag> Tags)
    {
        public string Replace(string text) => CucumberPickles.Interpolate(text, Columns, Cells);
    }
}
