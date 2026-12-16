using Proofmark.Expressions;
using Proofmark.Scenarios;
using Proofmark.Scenarios.Gherkin;
using Proofmark.Scenarios.Tests.Model;

namespace Proofmark.Fuzz;

/// <summary>
/// The Gherkin parser and scenarios as claims: no exception, and every diagnostic inside the document. Gherkin has no
/// printer, so the round trip goes through the claims: a clean document's claims print to a feature that reads back
/// to the same meanings and prints the same again.
/// </summary>
internal static class GherkinOracle
{
    public static void Check(string text)
    {
        var gherkin = GherkinParser.Parse(text);
        Positions.RequireInside(gherkin.Diagnostics, text, new Position(1, 1), "gherkin");
        OracleException.Require((gherkin.Document is null) == (gherkin.Diagnostics.Count > 0), "a document has a tree exactly when it has no diagnostics", text);

        var scenarios = ScenarioParser.Parse(text);
        Positions.RequireInside(scenarios.Diagnostics, text, new Position(1, 1), "scenarios");
        foreach (var claim in scenarios.Claims)
        {
            _ = ClaimPrinter.TryPrintScenario(claim, out _);
            if (scenarios.Diagnostics.Count == 0 && ClaimPrinter.TryPrintLine(claim, out var line))
            {
                var reread = ClaimParser.ParseLine(line, new Position(1, 1));
                var lineDetail = $"line: {OracleException.Quote(line)}\n{string.Join("\n", reread.Diagnostics.Select(static d => d.Render()))}";
                OracleException.Require(reread is { Line: Claim, Diagnostics.Count: 0 }, "a scenario printed as a line parses cleanly", text, lineDetail);
                OracleException.Require(string.Equals(Meaning.Of((Claim)reread.Line!), Meaning.Of(claim), StringComparison.Ordinal), "scenario to line to claim keeps the meaning", text, $"{lineDetail}\nbefore: {Meaning.Of(claim)}\nafter:  {Meaning.Of((Claim)reread.Line!)}");
            }
        }

        if (scenarios.Diagnostics.Count > 0 || scenarios.Claims.Count == 0 || !ClaimPrinter.TryPrintFeature("Fuzz", scenarios.Claims, out var feature))
        {
            return;
        }

        var meanings = scenarios.Claims.Select(Shape).ToList();
        var back = ScenarioParser.Parse(feature);
        var detail = $"feature:\n{feature}\n{string.Join("\n", back.Diagnostics.Select(static d => d.Render()))}";
        OracleException.Require(back.Diagnostics.Count == 0, "a printed feature parses cleanly", text, detail);
        OracleException.Require(back.Claims.Select(Shape).SequenceEqual(meanings, StringComparer.Ordinal), "feature to claims to feature keeps every meaning and example", text, $"{detail}\nbefore: {string.Join("\n        ", meanings)}\nafter:  {string.Join("\n        ", back.Claims.Select(Shape))}");
        OracleException.Require(ClaimPrinter.TryPrintFeature("Fuzz", back.Claims, out var again) && string.Equals(again, feature, StringComparison.Ordinal), "printing a feature is stable", text, detail);
    }

    /// <summary>A claim's meaning and its examples' names, columns and cells (the printer writes no Examples tags).</summary>
    private static string Shape(Claim claim) => Meaning.Of(claim) + string.Concat(claim.Examples.Select(static e =>
        $"  examples {e.Name} | {string.Join(" | ", e.Columns)} | {string.Join(" / ", e.Rows.Select(static r => string.Join(" | ", r.Select(static c => c.Text))))}"));
}
