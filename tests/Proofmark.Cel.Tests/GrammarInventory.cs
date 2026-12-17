using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// Token kinds, node kinds, value kinds, type kinds and the spec surface's additions to CEL are exactly the listed sets.
/// A new spec form is counted here, and recorded in the Decision Log, before it is admitted.
/// </summary>
public sealed class GrammarInventory
{
    [Fact]
    public void Token_kinds_are_exactly_these() => Assert.Equal(
        "End Unknown Identifier IntLiteral UintLiteral DoubleLiteral StringLiteral BytesLiteral True False Null In Plus Minus Star Slash Percent Bang "
        + "EqualEqual BangEqual Less LessEqual Greater GreaterEqual AndAnd OrOr Question Colon Dot Comma OpenParen CloseParen OpenBracket "
        + "CloseBracket OpenBrace CloseBrace Arrow Assign QuotedName",
        string.Join(" ", Enum.GetNames<TokenKind>()));

    [Fact]
    public void Node_kinds_are_cels_plus_the_lambda()
        => Assert.Equal("Constant Identifier Select Call List Map Comprehension Lambda", string.Join(" ", Enum.GetNames<ExprKind>()));

    [Fact]
    public void Value_kinds_are_exactly_these()
        => Assert.Equal("Null Bool Int Uint Double String Bytes List Map Error Type Timestamp Duration Optional", string.Join(" ", Enum.GetNames<ValueKind>()));

    [Fact]
    public void Type_kinds_are_exactly_these()
        => Assert.Equal("Dyn Null Bool Int Uint Double String Bytes List Map Function Parameter Error Type Timestamp Duration Optional", string.Join(" ", Enum.GetNames<TypeKind>()));

    [Fact]
    public void Spec_surface_additions_are_exactly_these_each_refused_by_strict_cel()
    {
        Assert.Equal("NamedArgument Lambda ZeroArgumentLambda DefinitionLambda", string.Join(" ", Enum.GetNames<SpecForm>()));
        var examples = new Dictionary<SpecForm, (string Text, bool Definition, string Strict)>
        {
            [SpecForm.NamedArgument] = ("NewPet(name: \"Rex\")", false, "PM0409 named arguments aren't CEL; pass 'name' by position"),
            [SpecForm.Lambda] = ("Map(xs, x => x + 1)", false, "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)"),
            [SpecForm.ZeroArgumentLambda] = ("Later(() => Ok)", false, "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)"),
            [SpecForm.DefinitionLambda] = ("x => x + 1", true, "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)"),
        };
        Assert.Equal(Enum.GetValues<SpecForm>(), examples.Keys);
        foreach (var (text, definition, strict) in examples.Values)
        {
            var source = new Source(text);
            Assert.True((definition ? Spec.ParseDefinitionValue(source) : Spec.Parse(source)).Succeeded, text);
            Assert.Equal(strict, Parser.Parse(source).Diagnostics[0].ToString());
        }
    }

    /// <summary>
    /// CEL's optional types are CEL, not spec forms (Decision Log, 2026-12-17): strict CEL reads each, the spec surface
    /// reads it to the same tree, and no token or <see cref="SpecForm"/> was added for them.
    /// </summary>
    [Theory]
    [InlineData("a.?b", "_?._")]
    [InlineData("a[?k]", "_[?_]")]
    [InlineData("[?x]", "[?x]")]
    [InlineData("{?k: v}", "{?k: v}")]
    [InlineData("o.optMap(v, v)", "optMap")]
    [InlineData("o.optFlatMap(v, v)", "optFlatMap")]
    public void Optional_syntax_is_cel_and_no_spec_form(string text, string form)
    {
        var strict = Parser.Parse(text).Expression;
        Assert.NotNull(strict);
        Assert.Equal(strict, Spec.Parse(text).Expression);
        Assert.Contains(form, strict switch
        {
            CallExpr call => call.Function,
            ComprehensionExpr loop => loop.Macro.Function,
            _ => strict.ToString(),
        }, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_operator_and_punctuation_lexes_to_its_kind()
    {
        var tokens = Lexer.Tokenize(new Source("+ - * / % ! == != < <= > >= && || ? : . , ( ) [ ] { } => = # 😀")).Tokens;
        Assert.Equal(
            "Plus Minus Star Slash Percent Bang EqualEqual BangEqual Less LessEqual Greater GreaterEqual AndAnd OrOr Question Colon Dot Comma "
            + "OpenParen CloseParen OpenBracket CloseBracket OpenBrace CloseBrace Arrow Assign Unknown Unknown End",
            string.Join(" ", tokens.Select(t => t.Kind)));
        Assert.Equal("😀", tokens[^2].Text);
        Assert.Empty(Lexer.Tokenize(new Source("a ── b ──▶ c")).Diagnostics);
    }

    [Fact]
    public void Every_node_kind_is_one_class()
    {
        Expr[] nodes =
        [
            new ConstantExpr(Value.Of(1L)), new IdentifierExpr("a"), new SelectExpr(new IdentifierExpr("a"), "b"),
            new CallExpr(null, "f", []), new ListExpr([]), new MapExpr([]), Parser.Parse("a.all(x, x)").Expression!,
            new LambdaExpr(["x"], new IdentifierExpr("x")),
        ];
        Assert.Equal(Enum.GetValues<ExprKind>(), nodes.Select(n => n.Kind));
    }

    [Fact]
    public void What_only_the_core_builds_has_no_public_constructor_and_what_a_host_builds_does()
    {
        static int Public(Type type) => type.GetConstructors().Count(static c => c.GetParameters().Length > 0);
        Assert.All([typeof(Token), typeof(LexResult), typeof(ParseResult), typeof(CheckResult)], static t => Assert.Equal(0, Public(t)));
        Assert.All([typeof(Source), typeof(Position), typeof(Span), typeof(MapEntry), typeof(FunctionOverload), typeof(Diagnostic)], static t => Assert.NotEqual(0, Public(t)));
    }
}
