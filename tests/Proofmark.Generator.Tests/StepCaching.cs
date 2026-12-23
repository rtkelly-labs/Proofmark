using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// The generator's caching budget, from Roslyn's step tracking: the generator runs in every compilation and on every
/// IDE keystroke, so an edit that cannot change the output must reuse every step, and must not read a doc comment in
/// a file it did not touch. Each test also counts what it examined, so an empty run can't pass.
/// </summary>
public sealed class StepCaching
{
    private const string Shop = """
        public class Shop
        {
            /// <summary>Pays.</summary>
            /// <code>a ── Pay(x =&gt; x + 1) ──▶ b</code>
            public int Pay(int amount)
            {
                var total = amount * 2;
                return total;
            }

            /// <code lang="gherkin">
            /// Scenario: refund
            ///   When a ── Refund()
            ///   Then b
            /// </code>
            public void Refund() { }
        }
        """;

    private const string Cart = """
        namespace Store
        {
            /// <code>
            /// [] ── Total() ──▶ 0
            /// [1, 2] ── Total() ──▶ 3
            /// </code>
            public class Cart
            {
                /// <code>[] ── Count ──▶ 0</code>
                public int Count => 0;

                private static int Helper(int x) => x;
            }
        }
        """;

    private const string Plain = """
        public static class Plain
        {
            public static int Twice(int x) => x * 2;
        }
        """;

    // Bound members of Shop (Pay, Refund) and Cart (the type and Count).
    private const int ClaimMembers = 4;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Edits that change no claim, no claim's position and no member's signature.</summary>
    public static TheoryData<string, int, string, string> UnrelatedEdits() => new()
    {
        { "a statement in a method body with claims", 0, "amount * 2", "amount * 3" },
        { "spaces inside a line", 0, "var total =", "var  total  =" },
        { "a comment at the end of a line", 1, "=> x;", "=> x; // same" },
        { "a method in a file without claims", 2, "x * 2", "x + x" },
    };

    [Theory]
    [MemberData(nameof(UnrelatedEdits))]
    public void An_unrelated_edit_reuses_every_step_and_gives_the_same_members(string edit, int file, string find, string replace)
    {
        var compilation = Driver.Compile(Shop, Cart, Plain);
        var first = Driver.Create().RunGenerators(compilation, Token);

        var second = first.RunGenerators(Edit(compilation, file, find, replace), Token);

        var steps = ValueSteps(second);
        Assert.Equal(2 * ClaimMembers, steps.Count(step => step.Name is TrackingNames.DocMembers or TrackingNames.ClaimMembers));
        Assert.All(steps, step => Assert.True(Reused(step.Reason), $"{edit}: step {step.Name} was {step.Reason}"));
        Assert.Equal(Members(first), Members(second));
        Assert.Equal(ClaimMembers, Members(second).Count);
    }

    [Fact]
    public void A_file_added_without_claims_reuses_every_step()
    {
        var compilation = Driver.Compile(Shop, Cart);
        var first = Driver.Create().RunGenerators(compilation, Token);

        var second = first.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(Plain, Driver.Parse, path: "/src/Plain.cs", cancellationToken: Token)), Token);

        Assert.All(ValueSteps(second), step => Assert.True(Reused(step.Reason), $"step {step.Name} was {step.Reason}"));
        Assert.Equal(Members(first), Members(second));
    }

    [Fact]
    public void An_edit_reads_doc_comments_only_in_the_edited_file()
    {
        // Binding is redone on every compilation (a signature elsewhere can change a member's ID), but reading a doc
        // comment is syntax alone: a file the edit did not touch is not read again.
        var compilation = Driver.Compile(Shop, Cart, Plain);
        var first = Driver.Create().RunGenerators(compilation, Token);

        var second = first.RunGenerators(Edit(compilation, 0, "amount * 2", "amount * 3"), Token);

        var reads = Driver.Outputs(second, TrackingNames.DocMembers).Select(o => ((DocMember?)o.Value, o.Reason)).ToList();
        Assert.Equal(
            [("M:Shop.Pay(System.Int32)", IncrementalStepRunReason.Unchanged), ("M:Shop.Refund", IncrementalStepRunReason.Unchanged),
             ("T:Store.Cart", IncrementalStepRunReason.Cached), ("P:Store.Cart.Count", IncrementalStepRunReason.Cached)],
            reads.Select(r => (r.Item1!.DocId, r.Reason)));
    }

    [Fact]
    public void The_same_text_parsed_again_gives_equal_members_at_every_step()
    {
        // Fresh trees share no objects with the first run, so only value equality can make the steps Unchanged: a
        // model that held a symbol, a node or a location, or compared a collection by reference, would be Modified.
        var first = Driver.Create().RunGenerators(Driver.Compile(Shop, Cart, Plain), Token);

        var second = first.RunGenerators(Driver.Compile(Shop, Cart, Plain), Token);

        var models = ValueSteps(second);
        Assert.Equal(2 * ClaimMembers, models.Count(step => step.Name is TrackingNames.DocMembers or TrackingNames.ClaimMembers));
        Assert.All(models, step => Assert.True(Reused(step.Reason), $"step {step.Name} was {step.Reason}"));
    }

    [Fact]
    public void A_moved_member_is_read_again_because_its_spot_moved()
    {
        // The other side of the budget: spots are absolute lines, as #line needs them, so a line added above a
        // member re-reads and changes that member, though its claims are the same.
        var compilation = Driver.Compile(Shop, Cart, Plain);
        var first = Driver.Create().RunGenerators(compilation, Token);

        var second = first.RunGenerators(Edit(compilation, 0, "var total", "\n        var total"), Token);

        var reasons = Driver.Outputs(second, TrackingNames.ClaimMembers).ToDictionary(o => ((DocMember)o.Value).DocId, o => o.Reason);
        Assert.True(Reused(reasons["M:Shop.Pay(System.Int32)"]), "Pay is above the new line");
        Assert.Equal(IncrementalStepRunReason.Modified, reasons["M:Shop.Refund"]);
        Assert.Equal(IncrementalStepRunReason.Cached, reasons["T:Store.Cart"]);
    }

    [Fact]
    public void A_node_that_declares_nothing_gives_no_site()
    {
        // Roslyn binds every declaration the filter passes, so the guard is reached only directly: a block declares
        // nothing, and binding it must give no site rather than throw.
        var compilation = Driver.Compile(Shop);
        var body = compilation.SyntaxTrees.First().GetRoot(Token).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.BlockSyntax>().First();

        Assert.Null(DocReader.Bind(body, compilation.GetSemanticModel(body.SyntaxTree), Token));
    }

    private static bool Reused(IncrementalStepRunReason reason) => reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged;

    private static List<DocMember> Members(GeneratorDriver driver) =>
        [.. Driver.Outputs(driver, TrackingNames.ClaimMembers).Select(o => (DocMember)o.Value)];

    /// <summary>
    /// Every output of every tracked step and of the source output, with its step's name, except the bound sites and
    /// the compilation itself: a site holds the declaration's node, so a site in the edited file is new by
    /// construction, and every compilation is new; the reading after a site, and the binding after the compilation
    /// (an equatable result), are what must be reused.
    /// </summary>
    private static List<(string Name, IncrementalStepRunReason Reason)> ValueSteps(GeneratorDriver driver)
    {
        var result = driver.GetRunResult().Results.Single();
        return
        [
            .. result.TrackedSteps.Where(step => step.Key is not (TrackingNames.DocSites or "Compilation")).SelectMany(step => step.Value.SelectMany(run => run.Outputs.Select(o => (step.Key, o.Reason)))),
            .. result.TrackedOutputSteps.SelectMany(step => step.Value.SelectMany(run => run.Outputs.Select(o => (step.Key, o.Reason)))),
        ];
    }

    /// <summary>The compilation with the first <paramref name="find"/> in file <paramref name="file"/> replaced, reparsed incrementally.</summary>
    private static CSharpCompilation Edit(CSharpCompilation compilation, int file, string find, string replace)
    {
        var tree = compilation.SyntaxTrees.Single(t => t.FilePath == $"/src/File{file}.cs");
        var text = tree.GetText(Token);
        var at = text.ToString().IndexOf(find, StringComparison.Ordinal);
        Assert.True(at >= 0, find);
        return compilation.ReplaceSyntaxTree(tree, tree.WithChangedText(text.WithChanges(new TextChange(new TextSpan(at, find.Length), replace))));
    }

    [Fact]
    public void Binding_is_a_step_of_its_own()
    {
        var driver = Driver.Create().RunGenerators(Driver.Compile(Shop, Cart, Plain), Token);

        var bound = Assert.Single(Driver.Outputs(driver, TrackingNames.Bind));
        _ = Assert.IsType<Proofmark.Generator.Binding.BindResult>(bound.Value);
        Assert.Equal(IncrementalStepRunReason.New, bound.Reason);
    }
}
