using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Every literal form lexes to its value; out of range is an error, not a wrap.</summary>
public sealed class Literals
{
    [Theory]
    [InlineData("0", "0")]
    [InlineData("42", "42")]
    [InlineData("0x2A", "42")]
    [InlineData("0X2a", "42")]
    [InlineData("0x9fF", "2559")]
    [InlineData("'\\U0010ffff'", "\"\U0010FFFF\"")]
    [InlineData("9223372036854775807", "9223372036854775807")]
    [InlineData("-9223372036854775808", "-9223372036854775808")]
    [InlineData("-0x8000000000000000", "-9223372036854775808")]
    [InlineData("42u", "42u")]
    [InlineData("42U", "42u")]
    [InlineData("0x2Au", "42u")]
    [InlineData("18446744073709551615u", "18446744073709551615u")]
    [InlineData("2.5", "2.5")]
    [InlineData(".5", "0.5")]
    [InlineData("1e3", "1000.0")]
    [InlineData("1E-3", "0.001")]
    [InlineData("2.5e+2", "250.0")]
    [InlineData("-2.3e+1", "-23.0")]
    [InlineData("1e300", "1e+300")]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData("null", "null")]
    [InlineData("'tea'", "\"tea\"")]
    [InlineData("\"tea\"", "\"tea\"")]
    [InlineData("''", "\"\"")]
    [InlineData("'it\\'s'", "\"it's\"")]
    [InlineData("\"a\\\"b\"", "\"a\\\"b\"")]
    [InlineData("'\\a\\b\\f\\n\\r\\t\\v\\\\\\?\\`'", "\"\\u0007\\u0008\\u000c\\n\\r\\t\\u000b\\\\?`\"")]
    [InlineData("'\\x41\\101\\u0042\\U00000043'", "\"AABC\"")]
    [InlineData("1E3", "1000.0")]
    [InlineData("1e+2", "100.0")]
    [InlineData("25e-2", "0.25")]
    [InlineData("'\\u00ff'", "\"ÿ\"")]
    [InlineData("'\\U0001F600'", "\"😀\"")]
    [InlineData("'😀'", "\"😀\"")]
    [InlineData("r'\\d+'", "\"\\\\d+\"")]
    [InlineData("R\"\\n\"", "\"\\\\n\"")]
    [InlineData("'''a'b\nc'''", "\"a'b\\nc\"")]
    [InlineData("\"\"\"x\"\"\"", "\"x\"")]
    [InlineData("r'''\\x'''", "\"\\\\x\"")]
    [InlineData("b'tea'", "b\"tea\"")]
    [InlineData("B\"tea\"", "b\"tea\"")]
    [InlineData("b'\\xff\\000'", "b\"\\xff\\x00\"")]
    [InlineData("b'ÿ'", "b\"\\xc3\\xbf\"")]
    [InlineData("b'😀'", "b\"\\xf0\\x9f\\x98\\x80\"")]
    [InlineData("rb'\\x'", "b\"\\\\x\"")]
    [InlineData("bR'\\x'", "b\"\\\\x\"")]
    [InlineData("b'\"\\\\'", "b\"\\\"\\\\\"")]
    [InlineData("'\\u0001\\u007f'", "\"\\u0001\\u007f\"")]
    [InlineData("1 // a comment", "1")]
    [InlineData("\t1\r\n\f", "1")]
    public void Lexes_to_its_value(string literal, string value) => Scenario.Holds(literal, value);

    [Theory]
    [InlineData("9223372036854775808", "PM0106 9223372036854775808 is out of the int range; the largest int is 9223372036854775807")]
    [InlineData("-0x8000000000000001", "PM0106 0x8000000000000001 is out of the int range; the largest int is 9223372036854775807")]
    [InlineData("-99999999999999999999", "PM0106 99999999999999999999 is out of the int range; the largest int is 9223372036854775807")]
    [InlineData("'\\x4", "PM0107 '\\x' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\u12", "PM0107 '\\u' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\1 '", "PM0107 '\\1' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\12 '", "PM0107 '\\1' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\128'", "PM0107 '\\1' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\12a'", "PM0107 '\\1' isn't an escape; write \\\\ for a backslash")]
    [InlineData("-9223372036854775809", "PM0106 9223372036854775809 is out of the int range; the largest int is 9223372036854775807")]
    [InlineData("99999999999999999999", "PM0106 99999999999999999999 is out of the int range; the largest int is 9223372036854775807")]
    [InlineData("18446744073709551616u", "PM0106 18446744073709551616u is out of the uint range; the largest uint is 18446744073709551615u")]
    [InlineData("1e999", "PM0115 1e999 is out of the double range")]
    [InlineData("'tea", "PM0102 the string starting at 1:1 is never closed; expected '")]
    [InlineData("\"tea\nx\"", "PM0102 the string starting at 1:1 is never closed; expected \"")]
    [InlineData("'''tea''", "PM0102 the string starting at 1:1 is never closed; expected '''")]
    [InlineData("'\\q'", "PM0107 '\\q' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\x4'", "PM0107 '\\x' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\xg1'", "PM0107 '\\x' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\1a'", "PM0107 '\\1' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'tea\rx'", "PM0102 the string starting at 1:1 is never closed; expected '")]
    [InlineData("1e+a", "PM0105 expected the end of the expression, but found 'e'")]
    [InlineData("1ex", "PM0105 expected the end of the expression, but found 'ex'")]
    [InlineData("'\\uD800'", "PM0107 '\\uD800' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\uDFFF'", "PM0107 '\\uDFFF' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\x41", "PM0102 the string starting at 1:1 is never closed; expected '")]
    [InlineData("'\\U00110000'", "PM0107 '\\U00110000' isn't an escape; write \\\\ for a backslash")]
    [InlineData("b'\\u0041'", "PM0107 '\\u' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\400'", "PM0107 '\\4' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\18'", "PM0107 '\\1' isn't an escape; write \\\\ for a backslash")]
    [InlineData("'\\", "PM0107 '\\' isn't an escape; write \\\\ for a backslash")]
    [InlineData("\u0661.\u0662", "PM0101 '\u0661' can't appear in an expression")]
    [InlineData("1\u0662", "PM0101 '\u0662' can't appear in an expression")]
    [InlineData("a\u0662", "PM0101 '\u0662' can't appear in an expression")]
    [InlineData("\uFF11", "PM0101 '\uFF11' can't appear in an expression")]
    public void Out_of_range_or_malformed_is_an_error(string literal, string diagnostic) => Scenario.Refused(literal, diagnostic);

    [Fact]
    public void A_literal_token_carries_its_value()
    {
        var tokens = Lexer.Tokenize(new Source("1 2u 2.5 'a' b'a' true false null in x")).Tokens;
        Assert.Equal(
            [TokenKind.IntLiteral, TokenKind.UintLiteral, TokenKind.DoubleLiteral, TokenKind.StringLiteral, TokenKind.BytesLiteral,
             TokenKind.True, TokenKind.False, TokenKind.Null, TokenKind.In, TokenKind.Identifier, TokenKind.End],
            tokens.Select(t => t.Kind));
        Assert.Equal(Value.Of(1L), tokens[0].Literal);
        Assert.Null(tokens[9].Literal);
    }

    [Fact]
    public void An_int_too_large_for_an_int_has_no_literal_value()
        => Assert.Null(Lexer.Tokenize(new Source("9223372036854775808")).Tokens[0].Literal);

    [Fact]
    public void A_name_may_start_with_an_underscore()
    {
        Assert.Equal("_a1", Lexer.Tokenize(new Source("_a1")).Tokens[0].Text);
        Assert.Equal("Zz", Lexer.Tokenize(new Source("Zz")).Tokens[0].Text);
    }

    [Fact]
    public void A_null_source_lexes_as_empty()
    {
        var end = Assert.Single(Lexer.Tokenize(null!).Tokens);
        Assert.Equal((TokenKind.End, ""), (end.Kind, end.Text));
    }
}
