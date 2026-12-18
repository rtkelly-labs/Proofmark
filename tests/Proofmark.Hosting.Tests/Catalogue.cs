using System.Text.RegularExpressions;
using Xunit;

namespace Proofmark.Hosting.Tests;

/// <summary>
/// Every code Proofmark.Hosting uses (PM09xx) is listed once in docs/12-errors.md, every listed one is used, and every
/// one is pinned by a failure scenario in this suite.
/// </summary>
public sealed partial class Catalogue
{
    private static readonly string Root = FindRoot();

    private static string Errors => File.ReadAllText(Path.Combine(Root, "docs", "12-errors.md"));

    private static IReadOnlyList<string> Used() =>
        [.. Directory.GetFiles(Path.Combine(Root, "src", "Proofmark.Hosting"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => UsedCode().Matches(File.ReadAllText(file)).Select(static m => m.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void Every_code_is_documented_once_and_every_documented_code_is_used()
    {
        var documented = CodeRow().Matches(Errors).Select(static m => m.Groups[1].Value).ToList();

        Assert.Equal(documented.Count, documented.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(["PM0901", "PM0902", "PM0903", "PM0904"], Used());
        Assert.Equal(Used(), documented.Where(static code => code.StartsWith("PM09", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_code_has_a_failure_scenario()
    {
        var scenarios = string.Concat(
            Directory.GetFiles(Path.Combine(Root, "tests", "Proofmark.Hosting.Tests"), "*.cs", SearchOption.AllDirectories)
                .Where(static file => !file.EndsWith("Catalogue.cs", StringComparison.Ordinal))
                .Select(File.ReadAllText));

        Assert.All(Used(), code => Assert.Contains($"error {code} at ", scenarios, StringComparison.Ordinal));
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

    [GeneratedRegex("\"(PM09\\d\\d)\"")]
    private static partial Regex UsedCode();

    [GeneratedRegex("^\\| (PM\\d{4}) \\|", RegexOptions.Multiline)]
    private static partial Regex CodeRow();
}
