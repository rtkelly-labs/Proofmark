using Proofmark.Expressions;
using Proofmark.Scenarios.Tests.Gherkin;

namespace Proofmark.Scenarios.Tests.Model;

/// <summary>
/// The valid texts the parser laws start from: representative claim lines covering every claim construct, every
/// expression that parses inside them, each claim printed as a feature, and Cucumber's good features.
/// </summary>
internal static class Corpora
{
    private static readonly string[] SeedClaims =
    [
        "1 ── Add(1, 2) ──▶ 3",
        "Ok(1) ── Map(x => x + 1) ──▶ Ok(2)",
        "Err(\"bad\") ── Map(x => x + 1) ──▶ Err(\"bad\")    (x not called)",
        "Some(2) ── Bind(x => Some(x * 3)) ──▶ Some(6)",
        "None ── Bind(x => Some(x * 3)) ──▶ None    skipped when empty",
        "seed: 10, [5, 2, 3] ── Fold((a, b) => a + b) ──▶ 20",
        "cart, card ── Place(cart, card) ──▶ Ok(1)    given Charge(card, 10) == Ok(1)",
        "cart ── Place(cart) ──▶ Err(\"declined\")    given Charge(card) == Err(\"declined\")    (audit not called)",
        "pet ── Create(pet) ──▶ Created    given Store(pet) == Saved",
        "[1, 2, 3] ── Filter(x => x > 1) ──▶ [2, 3]",
        "{'a': 1, 'b': 2} ── Lookup('b') ──▶ Some(2)",
        "f(a: 1, b: \"tea\") ──▶ true    given Ready() == true",
        "() => 1 ── Invoke() ──▶ 1",
        "xs ── All(x => x > 0 && x < 10) ──▶ true    all items stay in range",
        "\"tea\" ── Contains(\"e\") ──▶ true",
        "b\"\\x01\\x02\" ── Size() ──▶ 2",
        "1.5 ── Clamp(min: 0.0, max: 1.0) ──▶ 1.0",
        "true ? 1 : 2 ── Identity() ──▶ 1",
    ];

    private static readonly Lazy<IReadOnlyList<string>> LazyClaimLines = new(static () =>
        [.. SeedClaims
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

    /// <summary>Representative claim lines that read cleanly, one claim each.</summary>
    public static IReadOnlyList<string> ClaimLines => LazyClaimLines.Value;

    /// <summary>Every expression text that parsed inside a claim line.</summary>
    public static IReadOnlyList<string> Expressions => LazyExpressions.Value;

    /// <summary>Each claim line printed as a one-scenario feature that reads cleanly.</summary>
    public static IReadOnlyList<string> Features => LazyFeatures.Value;

    /// <summary>Cucumber's good features that Proofmark reads (English only).</summary>
    public static IReadOnlyList<string> Cucumber { get; } =
        [.. CucumberData.Features("good").Where(static f => !GherkinGood.LeftOut.ContainsKey(f)).Select(static f => CucumberData.Read("good", f))];
}
