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

    private sealed class Project(string? directory) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == "build_property.MSBuildProjectDirectory" ? directory : null;
            return value is not null;
        }
    }
}
