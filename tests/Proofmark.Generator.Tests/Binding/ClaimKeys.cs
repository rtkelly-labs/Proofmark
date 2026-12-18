using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Each claim's test carries its key, the same wherever the project is built: a doc claim's member ID, a .claims
/// claim's file relative to its project, then its block's and its own ordinal; the key names the test (a Claim trait)
/// and its timing.
/// </summary>
public sealed class ClaimKeys
{
    [Fact]
    public void A_claims_files_claims_are_keyed_by_the_file_relative_to_its_project_and_its_header()
    {
        var text = SourceText.From("M:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 5\n\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    1, 1 -- Add() --> 2\n");

        Assert.Equal(
            ["claims/lib.claims#1", "claims/lib.claims#2"],
            DocClaims.ClaimsFile.Read("/repo/tests/claims/lib.claims", text, TestContext.Current.CancellationToken, "claims\\lib.claims").Members.Select(member => member.Source));
        Assert.Equal(
            ["/repo/tests/claims/lib.claims#1", "/repo/tests/claims/lib.claims#2"],
            DocClaims.ClaimsFile.Read("/repo/tests/claims/lib.claims", text, TestContext.Current.CancellationToken).Members.Select(member => member.Source));
    }

    [Theory]
    [InlineData("/repo/tests", "/repo/tests/claims/lib.claims", "claims/lib.claims")]
    [InlineData("/repo/tests/", "/repo/tests/claims/lib.claims", "claims/lib.claims")]
    [InlineData("/repo/tests", "/elsewhere/lib.claims", null)]
    [InlineData("/repo/tests", "/repo/tests", null)]
    [InlineData("/repo/tests", "/repo/tests2/lib.claims", null)]
    [InlineData("/", "/lib.claims", null)]
    [InlineData("C:\\repo\\tests", "C:\\repo\\tests\\lib.claims", "lib.claims")]
    [InlineData("", "/repo/tests/lib.claims", null)]
    [InlineData(null, "/repo/tests/lib.claims", null)]
    public void A_file_is_named_relative_to_the_project_it_is_in(string? project, string path, string? relative) =>
        Assert.Equal(relative, ClaimGenerator.Relative(path, new Project(project)));

    [Fact]
    public void Each_claim_test_carries_its_key_and_times_itself_under_it()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Calc
            {
                /// <summary>Adds.</summary>
                public static int Add(int a, int b) => a + b;
            }
            """).GenerateClaims("M:Lib.Calc.Add(System.Int32,System.Int32)\n    1, 1 -- Add() --> 2\n");

        var text = string.Join("\n", generated.Sources.Values);
        Assert.Contains("""[global::Xunit.Trait("Claim", "/tests/claims/lib.claims#1.1")]""", text, StringComparison.Ordinal);
        Assert.Contains("""global::Proofmark.Testing.ClaimTiming.Start("/tests/claims/lib.claims#1.1", 2);""", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Claims_a_header_splits_between_overloads_keep_their_places_under_it()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Calc
            {
                /// <summary>An int.</summary>
                public static int Same(int x) => x;

                /// <summary>A sum.</summary>
                public static int Same(int x, int y) => x + y;
            }
            """).GenerateClaims("Lib.Calc.Same\n    (one = 1)\n    1 -- Same() --> 1\n    1, 2 -- Same() --> 3\n    2 -- Same() --> 2\n");

        var text = string.Join("\n", generated.Sources.Values);
        Assert.Empty(generated.Diagnostics);
        Assert.Equal(
            ["/tests/claims/lib.claims#1.1", "/tests/claims/lib.claims#1.2", "/tests/claims/lib.claims#1.3"],
            System.Text.RegularExpressions.Regex.Matches(text, "Trait\\(\"Claim\", \"([^\"]+)\"\\)").Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal));
    }

    private sealed class Project(string? directory) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == "build_property.MSBuildProjectDirectory" ? directory : null;
            return value is not null;
        }
    }
}
