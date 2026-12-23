using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// GeneratorBinding, reading half: a doc comment's claim blocks are found, decoded and bound to the member the
/// comment belongs to, each line keeping where it was written.
/// </summary>
public sealed class DocClaimReading
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const string Option = """
        namespace Shop
        {
            public sealed class Option<T>
            {
                /// <summary>Maps the value.</summary>
                /// <remarks>
                /// <code>
                /// Some(2) ── Map(x =&gt; x + 1) ──▶ Some(3)
                ///
                /// None    ── Map(f)          ──▶ None    (f not called)
                /// </code>
                /// </remarks>
                public Option<TOut> Map<TOut>(System.Func<T, TOut> f) => null!;
            }
        }
        """;

    [Fact]
    public void A_block_binds_to_its_member_by_documentation_ID()
    {
        var member = Assert.Single(Driver.Members(Option));

        Assert.Equal("M:Shop.Option`1.Map``1(System.Func{`0,``0})", member.DocId);
        Assert.Equal(DocMemberKind.Method, member.Kind);
        Assert.Equal("Map", member.Name);
        Assert.Equal(new SourceSpot("/src/File0.cs", 13, 9), member.Spot);
    }

    [Fact]
    public void Lines_are_decoded_trimmed_and_blank_lines_dropped()
    {
        var block = Assert.Single(Assert.Single(Driver.Members(Option)).Blocks);

        Assert.Null(block.Lang);
        Assert.Equal(
            ["Some(2) ── Map(x => x + 1) ──▶ Some(3)", "None    ── Map(f)          ──▶ None    (f not called)"],
            block.Lines.Select(l => l.Text));
    }

    [Fact]
    public void Each_line_keeps_its_source_spot_and_decoded_columns_map_back()
    {
        var line = Assert.Single(Driver.Members(Option)).Blocks[0].Lines[0];

        Assert.Equal(new SourceSpot("/src/File0.cs", 8, 13), line.Spot);
        Assert.Equal("Some(2) ── Map(x =&gt; x + 1) ──▶ Some(3)", line.Raw);
        // '+' is at index 22 decoded, but sits after the 4-character entity &gt; in the source.
        Assert.Equal(13 + 22 + 3, line.SourceColumn(line.Text.IndexOf('+', StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("public Shop() { }", "M:Shop.#ctor", "Constructor", "Shop")]
    [InlineData("static Shop() { }", "M:Shop.#cctor", "Constructor", "Shop")]
    [InlineData("public int Count => 0;", "P:Shop.Count", "Property", "Count")]
    [InlineData("public int this[int i] => i;", "P:Shop.Item(System.Int32)", "Indexer", "this[]")]
    [InlineData("public event System.Action E { add { } remove { } }", "E:Shop.E", "Event", "E")]
    [InlineData("public event System.Action F;", "E:Shop.F", "Event", "F")]
    [InlineData("public int Size;", "F:Shop.Size", "Field", "Size")]
    [InlineData("~Shop() { }", "M:Shop.Finalize", "Finalizer", "~Shop")]
    [InlineData("public static Shop operator +(Shop a, Shop b) => a;", "M:Shop.op_Addition(Shop,Shop)", "Operator", "op_Addition")]
    [InlineData("public static implicit operator int(Shop a) => 0;", "M:Shop.op_Implicit(Shop)~System.Int32", "Operator", "op_Implicit")]
    [InlineData("public static void Pay() { }", "M:Shop.Pay", "Method", "Pay")]
    public void Every_kind_of_member_binds(string declaration, string docId, string kind, string name)
    {
        var member = Assert.Single(Driver.Members($$"""
            public class Shop
            {
                /// <code>a ── b ──▶ c</code>
                {{declaration}}
            }
            """));

        Assert.Equal((docId, kind, name), (member.DocId, member.Kind.ToString(), member.Name));
    }

    [Fact]
    public void A_types_block_binds_to_the_type()
    {
        var member = Assert.Single(Driver.Members("""
            /// <code>Some 5 ──▶ a value</code>
            public record Shop;
            """));

        Assert.Equal(("T:Shop", "Type", "Shop"), (member.DocId, member.Kind.ToString(), member.Name));
    }

    [Fact]
    public void A_block_without_an_arrow_or_in_another_language_is_not_a_claim_block_but_a_gherkin_block_always_is()
    {
        var member = Assert.Single(Driver.Members("""
            public class Shop
            {
                /// <code>var x = 1;</code>
                /// <code lang="gherkin">
                /// Given _stock.Count("tea") == 0
                /// Then response.ok
                /// </code>
                /// <code	lang='csharp'>a ──▶ b</code>
                /// <code lang="mermaid">A --> B</code>
                /// <code lang="claims">a --> b</code>
                public void Pay() { }

                /// <summary>a ──▶ b</summary>
                /// <code>var x = 1;</code>
                public void Refund() { }

                /// <code>no arrow here</code>
                public void Cancel() { }
            }
            """));

        Assert.Equal("M:Shop.Pay", member.DocId);
        Assert.Equal(["gherkin", "claims"], member.Blocks.Select(b => b.Lang));
        Assert.Equal(["Given _stock.Count(\"tea\") == 0", "Then response.ok"], member.Blocks[0].Lines.Select(l => l.Text));
    }

    [Fact]
    public void A_gherkin_block_in_single_quotes_passes_the_filter_without_an_arrow()
    {
        var member = Assert.Single(Driver.Members("""
            public class Shop
            {
                /// <code lang='gherkin'>
                /// Then response.ok
                /// </code>
                public void Pay() { }
            }
            """));

        var block = Assert.Single(member.Blocks);
        Assert.Equal(("gherkin", "Then response.ok"), (block.Lang, Assert.Single(block.Lines).Text));
    }

    [Fact]
    public void Blocks_open_and_close_anywhere_on_a_line()
    {
        var blocks = Assert.Single(Driver.Members("""
            public class Shop
            {
                /// <remarks>One: <code>a ──▶ b</code> and two: <code>c ──▶ d</code><codeblock>x ──▶ y</codeblock></remarks>
                /// <code>e ──▶ f
                /// g ──▶ h</code>
                public void Pay() { }
            }
            """)).Blocks;

        Assert.Equal([["a ──▶ b"], ["c ──▶ d"], ["e ──▶ f", "g ──▶ h"]], blocks.Select(b => b.Lines.Select(l => l.Text).ToArray()));
    }

    [Fact]
    public void Multi_line_doc_comments_are_read_too()
    {
        var member = Assert.Single(Driver.Members("""
            public class Shop
            {
                /**
                 * <code>
                 * a ──▶ b
                 * </code>
                 */
                public void Pay() { }
            }
            """));

        var line = Assert.Single(Assert.Single(member.Blocks).Lines);
        Assert.Equal(("a ──▶ b", 5, 8), (line.Text, line.Spot.Line, line.Spot.Column));
    }

    [Fact]
    public void Claims_are_read_whatever_the_documentation_mode()
    {
        var none = CSharpParseOptions.Default.WithDocumentationMode(DocumentationMode.None);

        var member = Assert.Single(Driver.Members(none, Option));

        Assert.Equal(2, member.Blocks[0].Lines.Count);
        Assert.Equal(new SourceSpot("/src/File0.cs", 8, 13), member.Blocks[0].Lines[0].Spot);
    }

    [Fact]
    public void Ordinary_comments_and_undocumented_members_are_ignored()
    {
        Assert.Empty(Driver.Members("""
            public class Shop
            {
                // <code>a ──▶ b</code>
                public void Pay() { }

                public void Refund() { }

                /// <summary>No code.</summary> ──▶
                public void Cancel() { }
            }
            """));
    }

    [Theory]
    [InlineData("/// <code>a ──▶ b</code>", true)]
    [InlineData("/// <code>\n/// a ──▶ b\n/// </code>", true)]
    [InlineData("/// <code>a</code>\n/// <code>b ──▶ c</code>", true)]
    [InlineData("/// <code lang=\"gherkin\">\n/// Given x\n/// </code>", true)]
    [InlineData("/// <code lang=\"gherkin\">x</code>\n/// <code lang=\"gherkin\">y</code>", true)]
    [InlineData("/// <code>a -- f(a) --> b</code>", true)]
    [InlineData("/// <code>a -- f(a) --&gt; b</code>", true)]
    [InlineData("/// <code>a -- f(a)</code>", false)]
    [InlineData("/// a ──▶ b", false)]
    [InlineData("/// <code>a</code>", false)]
    [InlineData("// <code>a ──▶ b</code>", false)]
    public void The_syntax_filter_passes_only_members_whose_docs_may_hold_claims(string docs, bool passes)
    {
        // Documentation mode None makes each /// line its own trivia, so the filter must gather across lines.
        var options = CSharpParseOptions.Default.WithDocumentationMode(DocumentationMode.None);
        var tree = CSharpSyntaxTree.ParseText($"public class Shop\n{{\n{docs}\npublic void Pay() {{ }}\n}}", options, cancellationToken: Token);
        var method = tree.GetRoot(Token).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().Single();

        Assert.Equal(passes, DocReader.MayHaveClaims(method, Token));
    }

    [Theory]
    [InlineData("/// <code>a -- f(a) --&gt; b</code>", "a -- f(a) --> b")]
    [InlineData("/// <code>a -- f(a) --> b</code>", "a -- f(a) --> b")]
    [InlineData("/// <code>a ── f(a) ──▶ b</code>", "a ── f(a) ──▶ b")]
    public void A_block_holds_claims_when_a_line_has_an_outcome_arrow_in_either_spelling(string docs, string line)
    {
        var member = Assert.Single(Driver.Members($"public class Shop\n{{\n{docs}\npublic void Pay() {{ }}\n}}"));

        Assert.Equal(line, Assert.Single(Assert.Single(member.Blocks).Lines).Text);
    }

    [Fact]
    public void The_syntax_filter_stops_when_cancelled()
    {
        var tree = CSharpSyntaxTree.ParseText("/// <code>a ──▶ b</code>\npublic class Shop { }", cancellationToken: Token);
        var type = tree.GetRoot(Token).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Single();

        _ = Assert.Throws<OperationCanceledException>(() => DocReader.MayHaveClaims(type, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void A_block_is_read_whole_when_any_line_is_a_claim_and_ordinary_comments_beside_it_are_not()
    {
        var member = Assert.Single(Driver.Members("""
            public class Shop
            {
                // <code>x ──▶ y</code>
                /// <code>prose first
                /// a ──▶ b</code>
                public void Pay() { }
            }
            """));

        Assert.Equal(["prose first", "a ──▶ b"], Assert.Single(member.Blocks).Lines.Select(l => l.Text));
    }

    [Fact]
    public void A_declaration_in_broken_code_is_skipped()
    {
        // A method outside any type is a compile error, and the compiler puts it in a type of its own making
        // (<invalid-global-code>) that generated code can't name. The read must see the declaration and give nothing,
        // so the test can't pass on a comment the filter never looks at.
        const string Source = """
            namespace N
            {
                /// <code>a ──▶ b</code>
                void Pay() { }
            }
            """;
        var compilation = Driver.Compile(Source);

        var token = TestContext.Current.CancellationToken;
        var tree = compilation.SyntaxTrees.Single();
        var pay = tree.GetRoot(token).DescendantNodes().OfType<MethodDeclarationSyntax>().Single();

        Assert.True(DocReader.MayHaveClaims(pay, token));
        Assert.Null(DocReader.Bind(pay, compilation.GetSemanticModel(tree), token));
        Assert.Empty(Driver.Members(Source));
    }
}
