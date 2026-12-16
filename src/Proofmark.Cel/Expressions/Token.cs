using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>The kinds of token the lexer produces; the set is closed.</summary>
public enum TokenKind
{
    /// <summary>The end of the text; always the last token.</summary>
    End,

    /// <summary>A character that starts no token, such as <c>#</c> or <c>─</c>; the lexer goes on past it.</summary>
    Unknown,

    /// <summary>A name, such as <c>items</c>; reserved words are names the parser refuses.</summary>
    Identifier,

    /// <summary>An int literal, such as <c>42</c> or <c>0x2A</c>.</summary>
    IntLiteral,

    /// <summary>A uint literal, such as <c>42u</c>.</summary>
    UintLiteral,

    /// <summary>A double literal, such as <c>2.5</c>, <c>.5</c> or <c>1e3</c>.</summary>
    DoubleLiteral,

    /// <summary>A string literal, such as <c>"tea"</c>, <c>'tea'</c>, <c>r"\d"</c> or <c>"""tea"""</c>.</summary>
    StringLiteral,

    /// <summary>A bytes literal, such as <c>b"tea"</c>.</summary>
    BytesLiteral,

    /// <summary><c>true</c>.</summary>
    True,

    /// <summary><c>false</c>.</summary>
    False,

    /// <summary><c>null</c>.</summary>
    Null,

    /// <summary><c>in</c>.</summary>
    In,

    /// <summary><c>+</c>.</summary>
    Plus,

    /// <summary><c>-</c>.</summary>
    Minus,

    /// <summary><c>*</c>.</summary>
    Star,

    /// <summary><c>/</c>.</summary>
    Slash,

    /// <summary><c>%</c>.</summary>
    Percent,

    /// <summary><c>!</c>.</summary>
    Bang,

    /// <summary><c>==</c>.</summary>
    EqualEqual,

    /// <summary><c>!=</c>.</summary>
    BangEqual,

    /// <summary><c>&lt;</c>.</summary>
    Less,

    /// <summary><c>&lt;=</c>.</summary>
    LessEqual,

    /// <summary><c>&gt;</c>.</summary>
    Greater,

    /// <summary><c>&gt;=</c>.</summary>
    GreaterEqual,

    /// <summary><c>&amp;&amp;</c>.</summary>
    AndAnd,

    /// <summary><c>||</c>.</summary>
    OrOr,

    /// <summary><c>?</c>.</summary>
    Question,

    /// <summary><c>:</c>.</summary>
    Colon,

    /// <summary><c>.</c>.</summary>
    Dot,

    /// <summary><c>,</c>.</summary>
    Comma,

    /// <summary><c>(</c>.</summary>
    OpenParen,

    /// <summary><c>)</c>.</summary>
    CloseParen,

    /// <summary><c>[</c>.</summary>
    OpenBracket,

    /// <summary><c>]</c>.</summary>
    CloseBracket,

    /// <summary><c>{</c>.</summary>
    OpenBrace,

    /// <summary><c>}</c>.</summary>
    CloseBrace,

    /// <summary><c>=&gt;</c>, which separates a lambda's parameters from its body.</summary>
    Arrow,

    /// <summary><c>=</c>, which the parser refuses: there is no assignment.</summary>
    Assign,
}

/// <summary>One token: its kind, where it is, its text and, for a literal, its value.</summary>
/// <param name="Kind">The kind of token.</param>
/// <param name="Span">Where the token is in the source.</param>
/// <param name="Text">The token's text as written.</param>
/// <param name="Literal">
/// A literal's value; <c>null</c> for other tokens, and for an int literal too large for an int (which only a
/// leading minus can make valid: <c>-9223372036854775808</c>).
/// </param>
public readonly record struct Token(TokenKind Kind, Span Span, string Text, Value? Literal);

/// <summary>The tokens of a text, ending with <see cref="TokenKind.End"/>, and the faults in its literals.</summary>
/// <param name="Tokens">The tokens, in order; the last is always <see cref="TokenKind.End"/>.</param>
/// <param name="Diagnostics">Unterminated strings, bad escapes and literals out of range.</param>
public sealed record LexResult(IReadOnlyList<Token> Tokens, IReadOnlyList<Diagnostic> Diagnostics);
