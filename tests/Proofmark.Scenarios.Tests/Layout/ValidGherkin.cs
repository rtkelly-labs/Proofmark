using CsCheck;
using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Layout;

/// <summary>
/// Every spec Proofmark accepts is valid Gherkin: scenarios are read only through the Gherkin parser, which is proven
/// against Cucumber's test data, and every feature the printer writes is valid Gherkin that reads back as its claims.
/// </summary>
public sealed class ValidGherkin
{
    [Fact]
    public void Every_printed_feature_is_valid_Gherkin() => ClaimLines.Lines.Array[1, 4].Sample(static lines =>
    {
        var claims = lines.Select(line => Assert.IsType<Claim>(ClaimParser.ParseLine(line, new Position(1, 1)).Line)).ToList();

        Assert.True(ClaimPrinter.TryPrintFeature("Valid", claims, out var feature));

        var gherkin = GherkinParser.Parse(feature, TestContext.Current.CancellationToken);
        Assert.True(gherkin.Diagnostics.Count == 0, feature + "\n" + string.Join("\n", gherkin.Diagnostics));
        Assert.Equal(claims.Count, gherkin.Document!.Feature!.Children.Count);
        Assert.Equal(claims.Count, ScenarioParser.Parse(feature, TestContext.Current.CancellationToken).Claims.Count);
    });

    [Theory]
    [InlineData("Feature: f\n  Claim: c\n    When f()\n    Then 1\n", null)]
    [InlineData("Feature: f\n  Scenario: s\n    When f()\n    Then 1\n    Notes x not called\n", "PM0610")]
    [InlineData("Claims: f\n", "PM0610")]
    public void Proofmark_adds_no_keywords(string text, string? code)
    {
        var result = ScenarioParser.Parse(text, TestContext.Current.CancellationToken);

        Assert.Equal(code, result.Diagnostics.Count == 0 ? null : result.Diagnostics[0].Code);
        Assert.Empty(result.Claims);
    }

    [Fact]
    public void Every_accepted_spec_is_accepted_by_the_Gherkin_parser() => ClaimLines.Lines.Sample(static line =>
    {
        var claim = Assert.IsType<Claim>(ClaimParser.ParseLine(line, new Position(1, 1)).Line);
        Assert.True(ClaimPrinter.TryPrintFeature("Valid", [claim], out var feature));

        var accepted = ScenarioParser.Parse(feature, TestContext.Current.CancellationToken);

        Assert.Equal(GherkinParser.Parse(feature, TestContext.Current.CancellationToken).Document, accepted.Document);
    });
}
