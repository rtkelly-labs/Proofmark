using System.Text.RegularExpressions;
using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests;

/// <summary>
/// Every code slice 2 uses (PM0510–PM0519 and PM06xx) is listed once in docs/errors.md, every listed one is used,
/// every one is pinned by a failure scenario in this suite, and no public entry point throws for a catalogue example.
/// </summary>
public sealed partial class Catalogue
{
    private static readonly string Root = FindRoot();

    private static string Errors => File.ReadAllText(Path.Combine(Root, "docs", "errors.md"));

    private static IReadOnlyList<string> Used() =>
        [.. Directory.GetFiles(Path.Combine(Root, "src", "Proofmark.Scenarios"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => UsedCode().Matches(File.ReadAllText(file)).Select(static m => m.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void Every_code_is_documented_once_and_every_documented_code_is_used()
    {
        var documented = CodeRow().Matches(Errors).Select(static m => m.Groups[1].Value).ToList();

        Assert.Equal(documented.Count, documented.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Used(), documented.Where(static code => OwnCode().IsMatch(code)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_code_has_a_failure_scenario()
    {
        var scenarios = string.Concat(
            Directory.GetFiles(Path.Combine(Root, "tests", "Proofmark.Scenarios.Tests"), "*.cs", SearchOption.AllDirectories)
                .Where(static file => !file.EndsWith("Catalogue.cs", StringComparison.Ordinal))
                .Select(File.ReadAllText));

        Assert.All(Used(), code => Assert.Contains($"\"{code} ", scenarios, StringComparison.Ordinal));
    }

    [Fact]
    public void No_public_entry_point_throws_for_any_catalogue_example()
    {
        var examples = ExampleRow().Matches(Errors).Select(static m => m.Groups[1].Value.Replace("⏎", "\n", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(examples);
        foreach (var example in examples)
        {
            var steps = example.Replace("\n", "\n    ", StringComparison.Ordinal);
            var block = ClaimParser.ParseBlock(example, new Position(3, 5), TestContext.Current.CancellationToken);
            _ = ClaimParser.ParseLine(example, new Position(3, 5)).Diagnostics.Select(static d => d.Render()).ToList();
            _ = GherkinParser.Parse(example, TestContext.Current.CancellationToken);
            var claims = block.Claims
                .Concat(ScenarioParser.Parse(example, TestContext.Current.CancellationToken).Claims)
                .Concat(ScenarioParser.Parse($"Feature: f\n  Scenario: s\n    {steps}\n", TestContext.Current.CancellationToken).Claims)
                .Concat(ScenarioParser.Parse($"Feature: f\n  Background:\n    {steps}\n  Scenario: s\n    When f()\n    Then 1\n", TestContext.Current.CancellationToken).Claims);
            foreach (var claim in claims)
            {
                _ = ClaimPrinter.TryPrintLine(claim, out _);
                _ = ClaimPrinter.TryPrintScenario(claim, out _);
            }
        }
    }

    private static string FindRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "global.json")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }

    [GeneratedRegex("\"(PM05[1-9]\\d|PM06\\d\\d)\"")]
    private static partial Regex UsedCode();

    [GeneratedRegex("^(?:PM05[1-9]\\d|PM06\\d\\d)$")]
    private static partial Regex OwnCode();

    [GeneratedRegex("^\\| (PM\\d{4}) \\|", RegexOptions.Multiline)]
    private static partial Regex CodeRow();

    [GeneratedRegex("^\\| (?:PM05[1-9]\\d|PM06\\d\\d) \\| `([^`]+)`", RegexOptions.Multiline)]
    private static partial Regex ExampleRow();
}
