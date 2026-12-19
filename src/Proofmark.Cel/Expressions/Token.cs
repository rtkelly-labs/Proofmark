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

    /// <summary>
    /// A field name in backticks, such as <c>`content-type`</c>, for a field that isn't a plain name; its text is the name
    /// without the backticks. Only a selection takes one: <c>headers.`content-type`</c>.
    /// </summary>
    QuotedName,
}

/// <summary>One token, as the <see cref="Lexer"/> reads it: its kind, where it is, its text and, for a literal, its value.</summary>
public readonly record struct Token
{
    internal Token(TokenKind kind, Span span, string text, Value? literal)
    {
        Kind = kind;
        Span = span;
        Text = text;
        Literal = literal;
    }

    /// <summary>The kind of token.</summary>
    public TokenKind Kind { get; }

    /// <summary>Where the token is in the source.</summary>
    public Span Span { get; }

    /// <summary>The token's text as written.</summary>
    public string Text { get; }

    /// <summary>
    /// A literal's value; <c>null</c> for other tokens, and for an int literal too large for an int (which only a
    /// leading minus can make valid: <c>-9223372036854775808</c>).
    /// </summary>
    public Value? Literal { get; }
}

/// <summary>The tokens of a text, ending with <see cref="TokenKind.End"/>, and the faults in its literals.</summary>
public sealed record LexResult
{
    internal LexResult(IReadOnlyList<Token> tokens, IReadOnlyList<Diagnostic> diagnostics)
    {
        Tokens = Immutable.Copy(tokens);
        Diagnostics = Immutable.Copy(diagnostics);
    }

    /// <summary>The tokens, in order; the last is always <see cref="TokenKind.End"/>.</summary>
    public IReadOnlyList<Token> Tokens { get; }

    /// <summary>Unterminated strings, bad escapes and literals out of range.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
}
