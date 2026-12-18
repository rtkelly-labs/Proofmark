using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Proofmark.Regression.Tests.Gates;

/// <summary>
/// The catalogue law across every src assembly: every PM code used anywhere is documented exactly once in
/// docs/12-errors.md, every documented code is used, and every code is reached by a scenario or a regression case. Codes
/// are read from string literals (a constant, or the start of a message), never from comments, so a code named only in
/// a remark (PM0802, reserved) is not counted as used. The per-slice catalogue suites check their own ranges; this one
/// checks the ranges no slice owns alone (PM050x, PM07xx, PM08xx) and the whole.
/// </summary>
public sealed partial class CatalogueLaw
{
    private static readonly string ErrorsText = File.ReadAllText(Path.Combine(Repo.Root, "docs", "12-errors.md"));

    [Fact]
    public void Every_code_is_documented_exactly_once()
    {
        var documented = Documented();

        Assert.Empty(documented.GroupBy(static c => c, StringComparer.Ordinal).Where(static g => g.Count() > 1).Select(static g => g.Key));
        Assert.Equal(Used(), documented.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_code_is_reached_by_a_scenario_or_a_regression_case()
    {
        var tests = string.Concat(
            Directory.GetFiles(Path.Combine(Repo.Root, "tests"), "*", SearchOption.AllDirectories)
                .Where(static f => !Repo.IsBuildOutput(f) && (f.EndsWith(".cs", StringComparison.Ordinal) || f.Contains($"{Path.DirectorySeparatorChar}Cases{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
                .Where(static f => !f.EndsWith("Catalogue.cs", StringComparison.Ordinal) && !f.EndsWith("CatalogueLaw.cs", StringComparison.Ordinal))
                .Select(File.ReadAllText));

        var unreached = Used().Where(code => !tests.Contains(code, StringComparison.Ordinal)).ToList();

        Assert.True(unreached.Count == 0, "no scenario or regression case reaches " + string.Join(", ", unreached));
    }

    [Fact]
    public void A_code_in_a_comment_is_not_a_use() =>
        Assert.DoesNotContain("PM0802", Used());

    /// <summary>Every <c>PMxxxx</c> that a src string literal is, or starts with.</summary>
    private static List<string> Used() =>
        [.. Directory.GetFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(static f => !Repo.IsBuildOutput(f))
            .SelectMany(static f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: f, cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken)
                .DescendantTokens()
                .Where(static t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(static t => LiteralCode().Match(t.ValueText))
                .Where(static m => m.Success)
                .Select(static m => m.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    private static List<string> Documented() => [.. CodeRow().Matches(ErrorsText).Select(static m => m.Groups[1].Value)];

    [GeneratedRegex(@"^(PM\d{4})(?:$| )")]
    private static partial Regex LiteralCode();

    [GeneratedRegex(@"^\| (PM\d{4}) \|", RegexOptions.Multiline)]
    private static partial Regex CodeRow();
}
