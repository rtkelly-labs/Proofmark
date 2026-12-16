using Proofmark.Expressions;
using Proofmark.Scenarios.Tests.Gherkin;

namespace Proofmark.Scenarios.Tests.Model;

/// <summary>
/// The valid texts the parser laws start from: Resultful's claim lines (the parity snapshot in the generator suite),
/// every expression that parses inside them, each claim printed as a feature, and Cucumber's good features.
/// </summary>
internal static class Corpora
{
    private static readonly Lazy<IReadOnlyList<string>> LazyClaimLines = new(static () =>
        [.. File.ReadAllLines(Path.Combine(Root(), "tests", "Proofmark.Generator.Tests", "Parity", "resultful.claims"))
            .Where(static line => line.StartsWith("    ", StringComparison.Ordinal))
            .Select(static line => line.Trim())
            .Where(static line => ClaimParser.ParseLine(line, new Position(1, 1)) is { Line: Claim, Diagnostics.Count: 0 })
            .Distinct(StringComparer.Ordinal)]);

    private static readonly Lazy<IReadOnlyList<string>> LazyExpressions = new(static () =>
        [.. LazyClaimLines.Value
            .Select(static line => (Claim)ClaimParser.ParseLine(line, new Position(1, 1)).Line!)
            .SelectMany(static claim => claim.When.Inputs.Select(static i => i.Value)
                .Append(claim.When.Operation)
                .Concat(claim.Then.Select(static t => t.Text))
                .Concat(claim.Given.Select(static g => g.Text)))
            .Where(static text => text.Expression is not null)
            .Select(static text => text.Text)
            .Distinct(StringComparer.Ordinal)]);

    private static readonly Lazy<IReadOnlyList<string>> LazyFeatures = new(static () =>
        [.. LazyClaimLines.Value
            .Select(static line => ClaimPrinter.TryPrintFeature("Law", [(Claim)ClaimParser.ParseLine(line, new Position(1, 1)).Line!], out var feature) ? feature : null)
            .OfType<string>()
            .Where(static feature => ScenarioParser.Parse(feature).Diagnostics.Count == 0)]);

    /// <summary>Resultful's claim lines that read cleanly, one claim each.</summary>
    public static IReadOnlyList<string> ClaimLines => LazyClaimLines.Value;

    /// <summary>Every expression text that parsed inside a claim line.</summary>
    public static IReadOnlyList<string> Expressions => LazyExpressions.Value;

    /// <summary>Each claim line printed as a one-scenario feature that reads cleanly.</summary>
    public static IReadOnlyList<string> Features => LazyFeatures.Value;

    /// <summary>Cucumber's good features that Proofmark reads (English only).</summary>
    public static IReadOnlyList<string> Cucumber { get; } =
        [.. CucumberData.Features("good").Where(static f => !GherkinGood.LeftOut.ContainsKey(f)).Select(static f => CucumberData.Read("good", f))];

    private static string Root()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "global.json")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }
}
