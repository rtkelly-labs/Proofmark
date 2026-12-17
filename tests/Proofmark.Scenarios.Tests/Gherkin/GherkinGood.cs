using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Gherkin;

/// <summary>
/// Every file in Cucumber's <c>testdata/good</c> (at b823497) parses to Cucumber's expected tree, except the files
/// listed in <see cref="LeftOut"/>, each with its reason.
/// </summary>
public sealed class GherkinGood
{
    private const string EnglishOnly = "Proofmark reads English Gherkin only: steps are expressions, not prose";

    /// <summary>What Proofmark leaves out of Gherkin, and why. A left-out file must still be refused.</summary>
    public static readonly IReadOnlyDictionary<string, string> LeftOut = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["i18n_emoji.feature"] = EnglishOnly,
        ["i18n_fr.feature"] = EnglishOnly,
        ["i18n_no.feature"] = EnglishOnly,
        ["prefixed-keywords.feature"] = EnglishOnly,
        ["spaces_in_language.feature"] = EnglishOnly,
    };

    public static TheoryData<string> Supported() =>
        [.. CucumberData.Features("good").Where(file => !LeftOut.ContainsKey(file))];

    public static TheoryData<string> Unsupported() => [.. LeftOut.Keys];

    [Theory]
    [MemberData(nameof(Supported))]
    public void Gives_Cucumbers_tree(string file)
    {
        var result = GherkinParser.Parse(CucumberData.Read("good", file), TestContext.Current.CancellationToken);

        Assert.Empty(result.Diagnostics.Select(error => error.ToString()));
        Assert.Equal(CucumberData.ExpectedTree(file), CucumberData.Tree(result.Document!));
    }

    [Theory]
    [MemberData(nameof(Unsupported))]
    public void Left_out_files_are_refused(string file)
    {
        var text = CucumberData.Read("good", file);
        var result = GherkinParser.Parse(text, TestContext.Current.CancellationToken);

        Assert.Empty(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Claims);
        Assert.StartsWith("PM0614 ", result.Diagnostics[0].ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_left_out_file_is_vendored() =>
        Assert.Empty(LeftOut.Keys.Except(CucumberData.Features("good")));
}
