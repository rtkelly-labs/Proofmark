using System.Globalization;
using System.Text;
using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>
/// Splits a text into tokens, with CEL's lexis: ints (<c>42</c>, <c>0x2A</c>), uints (<c>42u</c>), doubles, strings
/// (quoted, raw and triple-quoted), bytes, <c>true</c>, <c>false</c>, <c>null</c>, operators and <c>//</c> comments.
/// A character that starts no token becomes an <see cref="TokenKind.Unknown"/> token and lexing goes on, so a host
/// can scan text that only partly is an expression.
/// </summary>
/// <example>
/// <code>
/// Lexer.Tokenize(new Source("a.b(1u)")) ──▶ IdentifierExpr Dot IdentifierExpr OpenParen UintLiteral CloseParen End
/// </code>
/// </example>
public static class Lexer
{
    /// <summary>The tokens of a text.</summary>
    /// <param name="source">The text, with its host position.</param>
    /// <returns>The tokens, ending with <see cref="TokenKind.End"/>, and any faults in literals.</returns>
    public static LexResult Tokenize(Source source)
    {
        source ??= new Source(string.Empty);
        var text = source.Text;
        // A token is about two characters on average, so this mostly avoids regrowing the list; capped, so a long
        // string or comment, which is one token or none, doesn't reserve a slot per two characters.
        var tokens = new List<Token>(Math.Min((text.Length / 2) + 2, 64));
        var diagnostics = new List<Diagnostic>();
        var at = 0;
        while (true)
        {
            at = SkipTrivia(text, at);
            if (at >= text.Length)
            {
                tokens.Add(new Token(TokenKind.End, new Span(at, at), string.Empty, null));
                return new LexResult(tokens, diagnostics);
            }

            var step = Next(source, at);
            tokens.Add(step.Token);
            if (step.Faults is { } faults)
            {
                foreach (var fault in faults)
                {
                    diagnostics.Add(fault);
                }
            }

            at = step.Next;
        }
    }

    /// <summary>Whether a character can be part of a backtick-quoted field name.</summary>
    internal static bool IsQuotable(char c) => c is '_' or '.' or '-' or '/' or ' ' || IsLetter(c) || IsDigit(c);

    /// <summary>Whether a field name can be written without backticks: a name that is no keyword.</summary>
    internal static bool IsPlainName(string name)
    {
        if (name.Length == 0 || !(name[0] == '_' || IsLetter(name[0])) || name is "true" or "false" or "null" or "in")
        {
            return false;
        }

        foreach (var c in name)
        {
            if (!(c == '_' || IsLetter(c) || IsDigit(c)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    private static bool IsLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static bool IsHex(char c) => c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private static char Peek(string text, int at, int ahead) => at + ahead < text.Length ? text[at + ahead] : '\0';

    private static int SkipTrivia(string text, int at)
    {
        while (at < text.Length)
        {
            if (text[at] is ' ' or '\t' or '\n' or '\r' or '\f')
            {
                at++;
            }
            else if (Peek(text, at, 0) == '/' && Peek(text, at, 1) == '/')
            {
                while (at < text.Length && text[at] != '\n')
                {
                    at++;
                }
            }
            else
            {
                return at;
            }
        }

        return at;
    }

    /// <summary>One token and where lexing goes next, with any faults in the literal or string it read.</summary>
    private readonly record struct Step(Token Token, int Next, List<Diagnostic>? Faults = null);

    private static Step Next(Source source, int at)
    {
        var text = source.Text;
        var c = text[at];
        if (IsDigit(c) || (c == '.' && IsDigit(Peek(text, at, 1))))
        {
            return Number(source, at);
        }

        if (c is '"' or '\'' || StringPrefix(text, at) > 0)
        {
            return Quoted(source, at);
        }

        if (c == '_' || IsLetter(c))
        {
            return Word(text, at);
        }

        return c == '`' && QuotedName(text, at) is { } quoted ? quoted : Operator(text, at);
    }

    /// <summary>
    /// A backtick-quoted field name, as CEL writes one: letters, digits, <c>_ . - /</c> and spaces, at least one, between
    /// backticks; <c>null</c> when what follows the backtick isn't one, so the backtick is an unknown character.
    /// </summary>
    private static Step? QuotedName(string text, int at)
    {
        var end = at + 1;
        while (end < text.Length && IsQuotable(text[end]))
        {
            end++;
        }

        if (end == at + 1 || end >= text.Length || text[end] != '`')
        {
            return null;
        }

        return new Step(new Token(TokenKind.QuotedName, new Span(at, end + 1), text.Substring(at + 1, end - at - 1), null), end + 1);
    }

    private static Step Word(string text, int at)
    {
        var start = at;
        while (at < text.Length && (text[at] == '_' || IsLetter(text[at]) || IsDigit(text[at])))
        {
            at++;
        }

        var word = text.Substring(start, at - start);
        var kind = word switch
        {
            "true" => TokenKind.True,
            "false" => TokenKind.False,
            "null" => TokenKind.Null,
            "in" => TokenKind.In,
            _ => TokenKind.Identifier,
        };
        Value? literal = kind switch
        {
            TokenKind.True => Value.True,
            TokenKind.False => Value.False,
            TokenKind.Null => Value.Null,
            _ => null,
        };
        return new Step(new Token(kind, new Span(start, at), word, literal), at);
    }

    private static Step Operator(string text, int at)
    {
        var (kind, length) = (text[at], Peek(text, at, 1)) switch
        {
            ('=', '=') => (TokenKind.EqualEqual, 2),
            ('!', '=') => (TokenKind.BangEqual, 2),
            ('<', '=') => (TokenKind.LessEqual, 2),
            ('>', '=') => (TokenKind.GreaterEqual, 2),
            ('&', '&') => (TokenKind.AndAnd, 2),
            ('|', '|') => (TokenKind.OrOr, 2),
            ('=', '>') => (TokenKind.Arrow, 2),
            ('+', _) => (TokenKind.Plus, 1),
            ('-', _) => (TokenKind.Minus, 1),
            ('*', _) => (TokenKind.Star, 1),
            ('/', _) => (TokenKind.Slash, 1),
            ('%', _) => (TokenKind.Percent, 1),
            ('!', _) => (TokenKind.Bang, 1),
            ('<', _) => (TokenKind.Less, 1),
            ('>', _) => (TokenKind.Greater, 1),
            ('?', _) => (TokenKind.Question, 1),
            (':', _) => (TokenKind.Colon, 1),
            ('.', _) => (TokenKind.Dot, 1),
            (',', _) => (TokenKind.Comma, 1),
            ('(', _) => (TokenKind.OpenParen, 1),
            (')', _) => (TokenKind.CloseParen, 1),
            ('[', _) => (TokenKind.OpenBracket, 1),
            (']', _) => (TokenKind.CloseBracket, 1),
            ('{', _) => (TokenKind.OpenBrace, 1),
            ('}', _) => (TokenKind.CloseBrace, 1),
            ('=', _) => (TokenKind.Assign, 1),
            _ => (TokenKind.Unknown, char.IsSurrogatePair(text[at], Peek(text, at, 1)) ? 2 : 1),
        };
        var next = at + length;
        return new Step(new Token(kind, new Span(at, next), kind == TokenKind.Unknown ? text.Substring(at, length) : OperatorText(kind), null), next);
    }

    // The text of an operator token, which is always the same: no copy of the source per token.
    private static string OperatorText(TokenKind kind) => kind switch
    {
        TokenKind.EqualEqual => "==",
        TokenKind.BangEqual => "!=",
        TokenKind.LessEqual => "<=",
        TokenKind.GreaterEqual => ">=",
        TokenKind.AndAnd => "&&",
        TokenKind.OrOr => "||",
        TokenKind.Arrow => "=>",
        TokenKind.Plus => "+",
        TokenKind.Minus => "-",
        TokenKind.Star => "*",
        TokenKind.Slash => "/",
        TokenKind.Percent => "%",
        TokenKind.Bang => "!",
        TokenKind.Less => "<",
        TokenKind.Greater => ">",
        TokenKind.Question => "?",
        TokenKind.Colon => ":",
        TokenKind.Dot => ".",
        TokenKind.Comma => ",",
        TokenKind.OpenParen => "(",
        TokenKind.CloseParen => ")",
        TokenKind.OpenBracket => "[",
        TokenKind.CloseBracket => "]",
        TokenKind.OpenBrace => "{",
        TokenKind.CloseBrace => "}",
        _ => "=",
    };

    private static Step Number(Source source, int at)
    {
        var text = source.Text;
        var start = at;
        if (Peek(text, at, 0) == '0' && Peek(text, at, 1) is 'x' or 'X' && IsHex(Peek(text, at, 2)))
        {
            at += 2;
            while (IsHex(Peek(text, at, 0)))
            {
                at++;
            }

            return Whole(source, start, start + 2, at, NumberStyles.AllowHexSpecifier);
        }

        at = Digits(text, at);
        var isDouble = false;
        if (Peek(text, at, 0) == '.' && IsDigit(Peek(text, at, 1)))
        {
            at++;
            at = Digits(text, at);
            isDouble = true;
        }

        if (Peek(text, at, 0) is 'e' or 'E' && (IsDigit(Peek(text, at, 1)) || (Peek(text, at, 1) is '+' or '-' && IsDigit(Peek(text, at, 2)))))
        {
            at += 2;
            at = Digits(text, at);
            isDouble = true;
        }

        if (!isDouble)
        {
            return Whole(source, start, start, at, NumberStyles.None);
        }

        var numberText = text.Substring(start, at - start);
        var token = new Token(TokenKind.DoubleLiteral, new Span(start, at), numberText, null);
        // The text is ASCII digits, '.', 'e' and a sign, so it always reads; a runtime that refuses an overflowing
        // double (rather than giving infinity) is out of range too. '|' evaluates both: no branch is left untaken.
        var read = double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number);
        if (!read | double.IsInfinity(number))
        {
            return new Step(token, at, [SyntaxErrors.DoubleTooLarge(source, token)]);
        }

        return new Step(new Token(token.Kind, token.Span, token.Text, Value.Of(number)), at);
    }

    /// <summary>An int or uint literal whose digits run from <paramref name="digits"/> to <paramref name="at"/>.</summary>
    private static Step Whole(Source source, int start, int digits, int at, NumberStyles style)
    {
        var text = source.Text;
        var isUint = Peek(text, at, 0) is 'u' or 'U';
        var numberText = text.Substring(digits, at - digits);
        if (isUint)
        {
            at++;
        }

        var span = new Span(start, at);
        var written = text.Substring(start, at - start);
        var fits = ulong.TryParse(numberText, style, CultureInfo.InvariantCulture, out var magnitude);
        if (isUint)
        {
            // Stryker disable once Conditional : a uint too large is refused with a diagnostic, so its token's value is never read
            var token = new Token(TokenKind.UintLiteral, span, written, fits ? Value.Of(magnitude) : null);
            return fits
                ? new Step(token, at)
                : new Step(token, at, [SyntaxErrors.IntTooLarge(source, token, "uint", "18446744073709551615u")]);
        }

        // An int above long.MaxValue has no literal value: only the parser, seeing a leading minus, can tell
        // whether it is the most negative int.
        return new Step(new Token(TokenKind.IntLiteral, span, written, fits && magnitude <= long.MaxValue ? Value.Of((long)magnitude) : null), at);
    }

    private static int Digits(string text, int at)
    {
        while (IsDigit(Peek(text, at, 0)))
        {
            at++;
        }

        return at;
    }

    /// <summary>The length of a string prefix (<c>r</c>, <c>b</c>, <c>rb</c>, <c>br</c>, any case) right before a quote, or 0.</summary>
    private static int StringPrefix(string text, int at)
    {
        static bool Raw(char c) => c is 'r' or 'R';
        static bool Byte(char c) => c is 'b' or 'B';
        var (a, b) = (Peek(text, at, 0), Peek(text, at, 1));
        if (((Raw(a) && Byte(b)) || (Byte(a) && Raw(b))) && Peek(text, at, 2) is '"' or '\'')
        {
            return 2;
        }

        return (Raw(a) || Byte(a)) && b is '"' or '\'' ? 1 : 0;
    }

    private static Step Quoted(Source source, int at)
    {
        var text = source.Text;
        var start = at;
        var prefix = text.Substring(at, StringPrefix(text, at));
        var raw = prefix.IndexOf("r", StringComparison.OrdinalIgnoreCase) >= 0;
        var bytes = prefix.IndexOf("b", StringComparison.OrdinalIgnoreCase) >= 0;
        at += prefix.Length;
        var quote = Peek(text, at, 0) == Peek(text, at, 1) && Peek(text, at, 1) == Peek(text, at, 2)
            ? new string(Peek(text, at, 0), 3)
            : Peek(text, at, 0).ToString();
        at += quote.Length;

        var content = new Content(bytes);
        List<Diagnostic>? faults = null;
        var closed = false;
        while (at < text.Length)
        {
            if (string.CompareOrdinal(text, at, quote, 0, quote.Length) == 0)
            {
                at += quote.Length;
                closed = true;
                break;
            }

            if (quote.Length == 1 && text[at] is '\n' or '\r')
            {
                break;
            }

            if (text[at] == '\\' && !raw)
            {
                at = Escape(source, text, at, content, ref faults);
                continue;
            }

            var length = char.IsSurrogatePair(text[at], Peek(text, at, 1)) ? 2 : 1;
            content.Written(text.Substring(at, length));
            at += length;
        }

        var kind = bytes ? TokenKind.BytesLiteral : TokenKind.StringLiteral;
        var span = new Span(start, at);
        if (!closed)
        {
            var unclosed = SyntaxErrors.String(source, span, quote);
            if (faults is null)
            {
                faults = [unclosed];
            }
            else
            {
                faults.Add(unclosed);
            }

            return new Step(new Token(kind, span, text.Substring(start, at - start), null), at, faults);
        }

        return new Step(new Token(kind, span, text.Substring(start, at - start), content.Value()), at, faults);
    }

    private static int Escape(Source source, string text, int at, Content content, ref List<Diagnostic>? faults)
    {
        var start = at;
        at++;
        var c = Peek(text, at, 0);
        at++;
        switch (c)
        {
            case 'a': content.Char('\a'); return at;
            case 'b': content.Char('\b'); return at;
            case 'f': content.Char('\f'); return at;
            case 'n': content.Char('\n'); return at;
            case 'r': content.Char('\r'); return at;
            case 't': content.Char('\t'); return at;
            case 'v': content.Char('\v'); return at;
            case '\\' or '\'' or '"' or '`' or '?': content.Char(c); return at;
            case 'x' or 'X' when Hex(text, ref at, 2) is { } h: content.Unit(h); return at;
            case 'u' when !content.IsBytes && Hex(text, ref at, 4) is { } u && IsScalar(u): content.CodePoint(u); return at;
            case 'U' when !content.IsBytes && Hex(text, ref at, 8) is { } u && IsScalar(u): content.CodePoint(u); return at;
            case >= '0' and <= '3' when Octal(text, ref at) is { } o: content.Unit(((c - '0') * 64) + o); return at;
        }

        at = Math.Min(at, text.Length);
        var fault = SyntaxErrors.Escape(source, new Span(start, at), text.Substring(start, at - start));
        if (faults is null)
        {
            faults = [fault];
        }
        else
        {
            faults.Add(fault);
        }

        return at;
    }

    /// <summary>The next <paramref name="count"/> hex digits as a number, consumed; or <c>null</c>, consuming nothing.</summary>
    private static int? Hex(string text, ref int at, int count)
    {
        if (at + count > text.Length || !int.TryParse(text.Substring(at, count), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var n))
        {
            return null;
        }

        at += count;
        return n;
    }

    /// <summary>The two octal digits after the first of a <c>\ooo</c> escape, as a number, consumed.</summary>
    private static int? Octal(string text, ref int at)
    {
        if (Peek(text, at, 0) is not (>= '0' and <= '7') || Peek(text, at, 1) is not (>= '0' and <= '7'))
        {
            return null;
        }

        var n = ((Peek(text, at, 0) - '0') * 8) + (Peek(text, at, 1) - '0');
        at += 2;
        return n;
    }

    private static bool IsScalar(int codePoint) => codePoint is (>= 0 and < 0xD800) or (> 0xDFFF and <= 0x10FFFF);

    /// <summary>A string or bytes literal's content as it is decoded.</summary>
    private sealed class Content(bool isBytes)
    {
        private readonly StringBuilder _text = new();
        private readonly List<byte> _bytes = [];

        public bool IsBytes { get; } = isBytes;

        /// <summary>A character as written (one code point): in bytes, its UTF-8 encoding.</summary>
        public void Written(string c)
        {
            if (IsBytes)
            {
                foreach (var b in Encoding.UTF8.GetBytes(c))
                {
                    _bytes.Add(b);
                }
            }
            else
            {
                _text.Append(c);
            }
        }

        /// <summary>A simple escape such as <c>\n</c>: an ASCII character.</summary>
        public void Char(char c) => Unit(c);

        /// <summary>An escaped unit (<c>\xHH</c> or <c>\ooo</c>): a byte in bytes, a code point in a string.</summary>
        public void Unit(int unit)
        {
            if (IsBytes)
            {
                _bytes.Add((byte)unit);
            }
            else
            {
                _text.Append((char)unit);
            }
        }

        /// <summary>A code point from <c>\u</c> or <c>\U</c>, which only strings allow.</summary>
        public void CodePoint(int codePoint) => _text.Append(char.ConvertFromUtf32(codePoint));

        public Value Value() => IsBytes ? Values.Value.OfBytes(_bytes) : Values.Value.Of(_text.ToString());
    }
}
