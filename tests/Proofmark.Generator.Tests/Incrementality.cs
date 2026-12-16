using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// What an edit makes the generator do again, from Roslyn's step tracking: editing one member's docs re-reads only
/// that member, and C# that carries no claims re-reads nothing. Each test also checks what it examined, so an empty
/// run can't pass.
/// </summary>
public sealed class Incrementality
{
    private static string Shop(string payClaim) => $$"""
        public class Shop
        {
            /// <code>{{payClaim}}</code>
            public void Pay() { }

            /// <code>a ── Refund() ──▶ b</code>
            public void Refund() { }
        }
        """;

    private const string Cart = """
        public class Cart
        {
            /// <code>[] ── Total() ──▶ 0</code>
            public int Total() => 0;
        }
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static bool Reused(IncrementalStepRunReason reason) => reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged;

    private static Dictionary<string, IncrementalStepRunReason> Members(GeneratorDriver driver) =>
        Driver.Outputs(driver, TrackingNames.ClaimMembers).ToDictionary(o => ((DocMember)o.Value).DocId, o => o.Reason);

    [Fact]
    public void Editing_one_members_docs_re_reads_only_that_member()
    {
        var compilation = Driver.Compile(Shop("a ── Pay() ──▶ b"), Cart);
        var driver = Driver.Create().RunGenerators(compilation, Token);
        var edited = compilation.ReplaceSyntaxTree(
            compilation.SyntaxTrees.First(),
            CSharpSyntaxTree.ParseText(Shop("a ── Pay() ──▶ c"), Driver.Parse, path: "/src/File0.cs", cancellationToken: Token));

        var reasons = Members(driver.RunGenerators(edited, Token));

        Assert.Equal(IncrementalStepRunReason.Modified, reasons["M:Shop.Pay"]);
        Assert.True(Reused(reasons["M:Shop.Refund"]), "Refund's block and spot are unchanged");
        Assert.True(Reused(reasons["M:Cart.Total"]), "Cart's file is untouched");
    }

    [Fact]
    public void An_edit_to_code_without_claims_re_reads_nothing()
    {
        var compilation = Driver.Compile(Shop("a ── Pay() ──▶ b"), Cart);
        var driver = Driver.Create().RunGenerators(compilation, Token);

        var reasons = Members(driver.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("class Other { }", Driver.Parse, cancellationToken: Token)), Token));

        Assert.Equal(3, reasons.Count);
        Assert.All(reasons.Values, reason => Assert.True(Reused(reason)));
    }

    [Fact]
    public void A_line_added_above_a_member_moves_its_spot_so_it_is_re_read()
    {
        // Spots are absolute lines, as #line needs them: a member below an edit that adds lines is re-read and
        // re-emitted, even though its claims are unchanged.
        var compilation = Driver.Compile(Shop("a ── Pay() ──▶ b"));
        var driver = Driver.Create().RunGenerators(compilation, Token);
        var edited = compilation.ReplaceSyntaxTree(
            compilation.SyntaxTrees.First(),
            CSharpSyntaxTree.ParseText(Shop("a ── Pay() ──▶ b\n    /// more"), Driver.Parse, path: "/src/File0.cs", cancellationToken: Token));

        var reasons = Members(driver.RunGenerators(edited, Token));

        Assert.Equal(IncrementalStepRunReason.Modified, reasons["M:Shop.Refund"]);
    }
}
