using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Token kinds, node kinds, value kinds and type kinds are exactly the listed sets.</summary>
public sealed class GrammarInventory
{
    [Fact]
    public void Token_kinds_are_exactly_these() => Assert.Equal(
        "End Unknown Identifier IntLiteral UintLiteral DoubleLiteral StringLiteral BytesLiteral True False Null In Plus Minus Star Slash Percent Bang "
        + "EqualEqual BangEqual Less LessEqual Greater GreaterEqual AndAnd OrOr Question Colon Dot Comma OpenParen CloseParen OpenBracket "
        + "CloseBracket OpenBrace CloseBrace Arrow Assign",
        string.Join(" ", Enum.GetNames<TokenKind>()));

    [Fact]
    public void Node_kinds_are_cels_plus_the_lambda()
        => Assert.Equal("Constant Identifier Select Call List Map Comprehension Lambda", string.Join(" ", Enum.GetNames<ExprKind>()));

    [Fact]
    public void Value_kinds_are_exactly_these()
        => Assert.Equal("Null Bool Int Uint Double String Bytes List Map Error", string.Join(" ", Enum.GetNames<ValueKind>()));

    [Fact]
    public void Type_kinds_are_exactly_these()
        => Assert.Equal("Dyn Null Bool Int Uint Double String Bytes List Map Function Parameter Error", string.Join(" ", Enum.GetNames<TypeKind>()));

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
