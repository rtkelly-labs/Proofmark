using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// How many bytes the generator's own steps may allocate, per declaration. The filter runs on every declaration of
/// every edited file at each keystroke, so it allocates nothing; reading a comment has a budget of the measured figure
/// with about a fifth of headroom. Roslyn's own costs are not counted. When a change is meant to cost more, raise the
/// budget in the same commit and say why.
/// </summary>
public sealed class AllocationBudgets
{
    private const string Shop = """
        public class Shop
        {
            /// <summary>Pays, with a claim per line and an escaped arrow.</summary>
            /// <code>
            /// seed: 10, [5, 2, 3] ── Fold((a, b) =&gt; a + b) ──▶ 20
            /// seed: 10, [] ── Fold((a, b) =&gt; a + b) ──▶ 10
            /// </code>
            public int Pay(int amount) => amount;

            /// <summary>Not documented with claims.</summary>
            public int Refund(int amount) => amount;

            private int Helper(int amount) => amount;
        }
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Pay", true)]
    [InlineData("Refund", false)]
    [InlineData("Helper", false)]
    public void The_filter_allocates_nothing(string method, bool mayHaveClaims)
    {
        var node = Method(Driver.Compile(Shop), method);
        Assert.Equal(mayHaveClaims, DocReader.MayHaveClaims(node, Token));

        var token = Token;
        var allocated = Bytes(() => _ = DocReader.MayHaveClaims(node, token));

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void Reading_a_comment_stays_within_its_budget()
    {
        const int Budget = 4_600;
        var compilation = Driver.Compile(Shop);
        var node = Method(compilation, "Pay");
        var site = DocReader.Bind(node, compilation.GetSemanticModel(node.SyntaxTree), Token)!;
        Assert.Equal(2, DocReader.Read(site, Token)!.Blocks[0].Lines.Count);

        var token = Token;
        var allocated = Bytes(() => _ = DocReader.Read(site, token));

        Assert.True(allocated <= Budget, $"reading Pay's comment allocated {allocated} bytes; its budget is {Budget}");
    }

    private static MethodDeclarationSyntax Method(Compilation compilation, string name) =>
        compilation.SyntaxTrees.Single().GetRoot(Token).DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == name);

    /// <summary>The bytes one call allocates on this thread, once warm: the least of three runs, so a one-off can't count.</summary>
    private static long Bytes(Action action)
    {
        action();
        var least = long.MaxValue;
        for (var run = 0; run < 3; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            action();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }
}
