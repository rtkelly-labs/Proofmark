using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Proofmark.Generator.Emit;
using Proofmark.Generator.Model;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Claim text is untrusted: a pull request or a referenced library's doc comments can put any text in front of the
/// generator, and what it writes is compiled and run in CI. Every fragment of a claim reaches the generated C# as a
/// string literal, a C# name checked as one, or code lowered from the parsed tree, never as the claim's own text
/// (docs/16-security.md, surface 1). Each row below wrote code from the claim's text before its fix.
/// </summary>
public sealed class HostileClaims
{
    private static string Calc(string claim) => $$"""
        namespace Lib;

        public static class Calc
        {
            /// <summary>Adds.</summary>
            /// <code>
            /// {{claim}}
            /// </code>
            public static int Add(int a, int b) => a + b;
        }
        """;

    /// <summary>The statement the claim's test runs: the generated line that holds <c>ClaimCheck</c>.</summary>
    private static string Check(Generated generated) =>
        generated.Sources.Values.Single().Split('\n').Single(static line => line.Contains("ClaimCheck.", StringComparison.Ordinal)).Trim();

    [Fact]
    public void A_throws_claim_names_its_type_from_the_parsed_name_not_its_text()
    {
        // Finding GEN-2: the text after throws went into typeof(...) as written, so a comment or any expression the
        // claim reader accepted became C#. CEL drops the comment; the C# is the name alone, and the claim's own text
        // reaches the test only as its display string.
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ throws System.ArgumentException // ), () => 0);")).Generate();

        Assert.Empty(generated.Diagnostics);
        Assert.Equal(
            "await global::Proofmark.Testing.ClaimCheck.Throws(\"2, 3 -- Add() --> throws System.ArgumentException // ), () => 0);\", typeof(System.ArgumentException), () => global::Lib.Calc.Add(2, 3));",
            Check(generated));
    }

    [Theory]
    [InlineData("throws f(1)", "'f(1)' after throws is not a type name; write one such as throws ArgumentException", 34)]
    [InlineData("throws System.`Argument Exception`", "'System.`Argument Exception`' after throws is not a type name; write one such as throws ArgumentException", 34)]
    [InlineData("throws f(1).Exception", "'f(1).Exception' after throws is not a type name; write one such as throws ArgumentException", 34)]
    [InlineData("throws has(System.Exception)", "'has(System.Exception)' after throws is not a type name; write one such as throws ArgumentException", 34)]
    [InlineData("throws \"System.Exception\"", "'\"System.Exception\"' after throws is not a type name; write one such as throws ArgumentException", 34)]
    public void A_throws_claim_that_names_no_type_is_PM0522(string outcome, string message, int column)
    {
        var generated = DocProject.Of(Calc($"2, 3 ── Add() ──▶ {outcome}")).Generate();

        Assert.Equal([$"PM0522 {DocProject.LibPath}(7,{column}): {message}"], generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public void A_claim_is_code_and_may_call_any_member_of_a_value_it_names()
    {
        // Not a defence: claims call .NET members, so a claim can reach reflection like any test can. What the generator
        // promises is that the test calls only what the claim's text names (docs/16-security.md, "not defended").
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ \"ab\".GetType().Assembly.GetName().Name.Length > 0")).Generate();

        Assert.Empty(generated.Diagnostics);
        Assert.Contains("(\"ab\").GetType().Assembly.GetName().Name.Length", Check(generated), StringComparison.Ordinal);
    }

    [Fact]
    public void A_quoted_field_is_PM0522_never_member_access()
    {
        // Finding GEN-1: x.`Length - 1` was written as x.Length - 1, which C# compiles as arithmetic the claim never
        // said, reading whatever static member the quoted text named.
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ \"ab\".`Length - 1`")).Generate();

        Assert.Equal(
            [$"PM0522 {DocProject.LibPath}(7,27): '`Length - 1`' is a quoted field, which has no C# member to read; write a plain name"],
            generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    /// <summary>Characters that end a C# line, hide text, or reorder it on screen, and those a literal must escape.</summary>
    private static readonly Gen<char> Hostile = Gen.Frequency(
        (4, Gen.Char),
        (1, Gen.Char["\"\\\n\r\t\0\u0085\u2028\u2029\u202e\u2066\u200b\ufeff{}#/*'`$@"]));

    [Fact]
    public void Any_text_is_one_string_literal_that_reads_back_as_itself() =>
        Gen.String[Hostile, 0, 40].Sample(static text =>
        {
            var literal = XunitV3Emitter.Literal(text);
            var parsed = SyntaxFactory.ParseExpression(literal);
            return parsed is LiteralExpressionSyntax { Token.ValueText: var value }
                && value == text
                && !parsed.ContainsDiagnostics
                && parsed.FullSpan.Length == literal.Length
                && !literal.Any(XunitV3Emitter.Escaped);
        });

    [Theory]
    [InlineData('\u0001', true)] // a control
    [InlineData('\u202e', true)] // right-to-left override, a format character
    [InlineData('\u200b', true)] // zero-width space, a format character
    [InlineData('\u2028', true)] // line separator
    [InlineData('\u2029', true)] // paragraph separator
    [InlineData('\ud800', true)] // a surrogate half
    [InlineData('\u0378', true)] // unassigned
    [InlineData('a', false)]
    [InlineData('\u00e9', false)]
    [InlineData('\u2500', false)] // the arrows' box-drawing line
    public void A_literal_escapes_exactly_the_characters_that_could_hide_or_break_it(char c, bool escaped) =>
        Assert.Equal(escaped, XunitV3Emitter.Escaped(c));

    [Theory]
    [InlineData("/src/Calc.cs")]
    [InlineData(@"C:\src\Calc.cs")]
    [InlineData("/src/a\"b.cs")]
    [InlineData("/src/a\u2028b.cs")]
    public void A_line_directive_maps_back_to_the_file_as_named_or_to_no_file(string path)
    {
        // Finding GEN-3: the path was written as an escaped string, but #line takes its file name as written, so a
        // backslash doubled and a quote ended the directive early.
        var spot = new SourceSpot(path, 7, 1);
        var test = new TestCase("Line_7", "claim", EquatableArray<TestTrait>.Empty, EquatableArray.Of(new TestStatement("_ = 1;", spot)), spot);
        var source = new XunitV3Emitter().Emit(new TestClass("Proofmark.Claims", "Calc_Add", EquatableArray.Of(test)));
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken);
        var statement = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<ExpressionStatementSyntax>().Single();

        Assert.Empty(tree.GetDiagnostics(TestContext.Current.CancellationToken));
        Assert.Equal(XunitV3Emitter.Mappable(path) ? path : "", statement.GetLocation().GetMappedLineSpan().Path);
    }
}
