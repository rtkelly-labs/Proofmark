using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.DocClaims;
using Xunit;
using static Microsoft.CodeAnalysis.IncrementalStepRunReason;

namespace Proofmark.Generator.Tests;

/// <summary>
/// What an edit makes the generator do again, from Roslyn's step tracking, with the two steps told apart. Binding
/// (<see cref="TrackingNames.DocSites"/>) runs again in every compilation; the read
/// (<see cref="TrackingNames.DocMembers"/>) runs again only for a member whose declaration is new, which is every
/// member of an edited file, and reports <see cref="IncrementalStepRunReason.Unchanged"/> when it yields an equal
/// member; a member of a file the edit did not touch is not read again, <see cref="IncrementalStepRunReason.Cached"/>.
/// Each test names every member it expects, so an empty run can't pass.
/// </summary>
public sealed class Incrementality
{
    private static string Shop(string payClaim, string payReturns = "int") => $$"""
        public class Shop
        {
            /// <code>{{payClaim}}</code>
            public {{payReturns}} Pay() => 0;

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

    /// <summary>Each member's (read, claim member) reasons on the driver's last run.</summary>
    private static Dictionary<string, (IncrementalStepRunReason Read, IncrementalStepRunReason Claim)> Steps(GeneratorDriver driver)
    {
        var reads = Driver.Outputs(driver, TrackingNames.DocMembers).ToDictionary(o => ((DocMember)o.Value).DocId, o => o.Reason);
        return Driver.Outputs(driver, TrackingNames.ClaimMembers).ToDictionary(o => ((DocMember)o.Value).DocId, o => (reads[((DocMember)o.Value).DocId], o.Reason));
    }

    private static Dictionary<string, (IncrementalStepRunReason, IncrementalStepRunReason)> RunEdited(string shop, params string[] others)
    {
        var compilation = Driver.Compile([Shop("a ── Pay() ──▶ b"), .. others]);
        var driver = Driver.Create().RunGenerators(compilation, Token);
        var edited = compilation.ReplaceSyntaxTree(
            compilation.SyntaxTrees.First(),
            CSharpSyntaxTree.ParseText(shop, Driver.Parse, path: "/src/File0.cs", cancellationToken: Token));
        return Steps(driver.RunGenerators(edited, Token));
    }

    [Fact]
    public void Editing_one_members_docs_changes_only_that_member()
    {
        Assert.Equal(
            new Dictionary<string, (IncrementalStepRunReason, IncrementalStepRunReason)>
            {
                ["M:Shop.Pay"] = (Modified, Modified),
                ["M:Shop.Refund"] = (Unchanged, Cached),
                ["M:Cart.Total"] = (Cached, Cached),
            },
            RunEdited(Shop("a ── Pay() ──▶ c"), Cart));
    }

    [Fact]
    public void A_file_added_without_claims_reads_no_member_again()
    {
        var compilation = Driver.Compile(Shop("a ── Pay() ──▶ b"), Cart);
        var driver = Driver.Create().RunGenerators(compilation, Token);

        var steps = Steps(driver.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("class Other { }", Driver.Parse, cancellationToken: Token)), Token));

        Assert.Equal(["M:Cart.Total", "M:Shop.Pay", "M:Shop.Refund"], steps.Keys.Order(StringComparer.Ordinal));
        Assert.All(steps.Values, reasons => Assert.Equal((Cached, Cached), reasons));
    }

    [Fact]
    public void Changing_only_a_return_type_leaves_the_member_cached()
    {
        // Correct today: a DocMember holds the doc ID, kind, name, spot and blocks, and a method's doc ID leaves out its
        // return type, so nothing the pipeline produces depends on the signature. This must change (Pay re-emitted, a
        // Modified claim member) once claims are bound to and typed against the member's signature.
        Assert.Equal(
            new Dictionary<string, (IncrementalStepRunReason, IncrementalStepRunReason)>
            {
                ["M:Shop.Pay"] = (Unchanged, Cached),
                ["M:Shop.Refund"] = (Unchanged, Cached),
            },
            RunEdited(Shop("a ── Pay() ──▶ b", payReturns: "long")));
    }

    [Fact]
    public void A_line_added_above_a_member_moves_its_spot_so_it_changes()
    {
        // Spots are absolute lines, as #line needs them: a member below an edit that adds lines is re-read and
        // re-emitted, even though its claims are unchanged.
        Assert.Equal(
            new Dictionary<string, (IncrementalStepRunReason, IncrementalStepRunReason)>
            {
                ["M:Shop.Pay"] = (Modified, Modified),
                ["M:Shop.Refund"] = (Modified, Modified),
            },
            RunEdited(Shop("a ── Pay() ──▶ b\n    /// more")));
    }
}
