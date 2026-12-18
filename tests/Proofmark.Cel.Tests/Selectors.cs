using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// Select, index and receiver calls chain left to right; reserved words can be fields and receiver calls, not names. A
/// field that isn't a plain name is written in backticks (<c>headers.`content-type`</c>) and printed back that way.
/// </summary>
public sealed class Selectors
{
    [Theory]
    [InlineData("a.b.c", "(. (. a b) c)")]
    [InlineData("a.b(1).c", "(. (a.b 1) c)")]
    [InlineData("a[0][1]", "(_[_] (_[_] a 0) 1)")]
    [InlineData("a.b[0].c(d)[e]", "(_[_] ((_[_] (. a b) 0).c d) e)")]
    [InlineData("f(a, b).g()", "((f a b).g)")]
    [InlineData("a.if", "(. a if)")]
    [InlineData("a.as()", "(a.as)")]
    [InlineData("a.for(1)", "(a.for 1)")]
    [InlineData("has(a.b.c)", "(has (. a b) c)")]
    [InlineData("[1, 2,]", "[1 2]")]
    [InlineData("{'a': 1, 'b': 2,}", "{\"a\":1 \"b\":2}")]
    [InlineData("f()", "(f)")]
    [InlineData("f(1,)", "(f 1)")]
    [InlineData("a.`b-c`.d", "(. (. a b-c) d)")]
    [InlineData("has(a.`foo.txt`)", "(has a foo.txt)")]
    public void Chains_left_to_right(string expression, string tree) => Assert.Equal(tree, Scenario.Tree(expression));

    [Theory]
    [InlineData("{'a': {'b': 2}}.a.b", "2")]
    [InlineData("{'a': [1, 2]}.a[1]", "2")]
    [InlineData("[[1, 2], [3]][0][1]", "2")]
    [InlineData("{'as': 1}.as", "1")]
    [InlineData("{1: 'x'}[1]", "\"x\"")]
    [InlineData("has({'a': 1}.a)", "true")]
    [InlineData("has({'a': 1}.b)", "false")]
    [InlineData("'tea'.size()", "3")]
    [InlineData("size('tea')", "3")]
    [InlineData("{'content-type': 'json'}.`content-type`", "\"json\"")]
    [InlineData("{'a b/c.d_9': 1}.`a b/c.d_9`", "1")]
    [InlineData("{'in': 1}.`in`", "1")]
    [InlineData("has({'/v1': 1}.`/v2`)", "false")]
    public void Selects_by_name_and_position(string expression, string value) => Scenario.Holds(expression, value);

    [Fact]
    public void Names_resolve_against_the_shape_and_the_bindings()
    {
        var shape = Shape.Empty.WithVariable("order", ExprType.MapOf(ExprType.String, ExprType.Int));
        var order = Value.Map([new(Value.Of("total"), Value.Of(120L))]);
        Scenario.Holds("order.total > 100", "true", shape, new Dictionary<string, Value> { ["order"] = order });
    }

    [Theory]
    [InlineData("a.`b`()", "PM0112 expected a field name after '.', but found 'b'")]
    [InlineData("a.``", "PM0112 expected a field name after '.', but found '`'")]
    [InlineData("a.`b", "PM0112 expected a field name after '.', but found '`'")]
    [InlineData("a.`b!`", "PM0112 expected a field name after '.', but found '`'")]
    [InlineData("`a`", "PM0103 expected a value, but found 'a'")]
    public void Backticks_quote_only_a_selected_field(string expression, string diagnostic) => Scenario.Refused(expression, diagnostic);

    [Theory]
    [InlineData("a.`b-c`", "a.`b-c`")]
    [InlineData("a.`in`.`ok`", "a.`in`.ok")]
    [InlineData("has(a.`1st`)", "has(a.`1st`)")]
    [InlineData("a.`_x`", "a._x")]
    [InlineData("a.`true`.`false`.`null`", "a.`true`.`false`.`null`")]
    public void A_field_that_isnt_a_plain_name_prints_in_backticks(string expression, string printed)
    {
        var tree = Parser.Parse(expression).Expression!;
        Assert.Equal(printed, Printer.Print(tree));
        Assert.Equal(tree, Parser.Parse(printed).Expression);
    }

    [Fact]
    public void A_plain_name_is_non_empty_and_holds_only_identifier_characters()
    {
        Assert.False(Lexer.IsPlainName(string.Empty));
        Assert.False(Lexer.IsPlainName("1st"));
        Assert.False(Lexer.IsPlainName("in"));
        Assert.False(Lexer.IsPlainName("a:b"));
        Assert.True(Lexer.IsPlainName("a_1"));
    }

    [Fact]
    public void A_backticked_field_lexes_as_one_quoted_name()
    {
        var tokens = Lexer.Tokenize(new Source("a.`content-type`")).Tokens;
        Assert.Equal(TokenKind.QuotedName, tokens[2].Kind);
        Assert.Equal("content-type", tokens[2].Text);
        Assert.Equal(new Span(2, 16), tokens[2].Span);
    }

    [Fact]
    public void A_field_that_cannot_be_spelled_is_refused_when_built()
    {
        var operand = new IdentifierExpr("a");

        Assert.Equal("field", Assert.Throws<ArgumentNullException>(() => new SelectExpr(operand, null!)).ParamName);
        Assert.Equal("field", Assert.Throws<ArgumentException>(() => new SelectExpr(operand, string.Empty)).ParamName);
        Assert.Equal("field", Assert.Throws<ArgumentException>(() => new SelectExpr(operand, "a:b")).ParamName);
        Assert.Equal("field", Assert.Throws<ArgumentException>(() => new SelectExpr(operand, "a`b")).ParamName);
    }

    [Fact]
    public void A_backticked_field_is_never_part_of_a_dotted_name()
    {
        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal)
        {
            ["a.b.c"] = Value.Of("dotted"),
            ["a"] = Value.Map([new(Value.Of("b.c"), Value.Of("field"))]),
        };
        Assert.Equal("\"field\"", Scenario.Runs("a.`b.c`", bindings).ToString());
        Assert.Equal("\"dotted\"", Scenario.Runs("a.b.c", bindings).ToString());
    }
}
