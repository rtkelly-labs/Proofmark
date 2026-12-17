using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Gherkin;

/// <summary>
/// Every file in Cucumber's <c>testdata/bad</c> (at b823497) is refused with exactly Cucumber's errors: the same
/// places, the same expected line kinds and the same found text. Proofmark words each error its own way, with a code.
/// </summary>
public sealed class GherkinBad
{
    public static TheoryData<string> Files() => [.. CucumberData.Features("bad")];

    [Theory]
    [MemberData(nameof(Files))]
    public void Gives_Cucumbers_errors(string file)
    {
        var text = CucumberData.Read("bad", file);
        var result = GherkinParser.Parse(text, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Document);
        Assert.Equal(CucumberData.ExpectedErrors(file), CucumberData.CucumberMessages(result, text));
        Assert.Equal(result.Document, ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Document);
    }
}
