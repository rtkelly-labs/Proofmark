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
        var scanner = new Scanner(source ?? new Source(string.Empty));
        scanner.Run();
        return new LexResult(scanner.Tokens, scanner.Diagnostics);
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

    private sealed class Scanner(Source source)
    {
        private readonly string _text = source.Text;
        private int _at;

        // A token is about two characters on average, so this mostly avoids regrowing the list; capped, so a long
        // string or comment, which is one token or none, doesn't reserve a slot per two characters.
        public List<Token> Tokens { get; } = new(Math.Min((source.Text.Length / 2) + 2, 64));

        public List<Diagnostic> Diagnostics { get; } = [];

        public void Run()
        {
            while (true)
            {
                SkipTrivia();
                if (_at >= _text.Length)
                {
                    Tokens.Add(new Token(TokenKind.End, new Span(_at, _at), string.Empty, null));
                    return;
                }

                Tokens.Add(Next());
            }
        }

        private void SkipTrivia()
        {
            while (_at < _text.Length)
            {
                if (_text[_at] is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    _at++;
                }
                else if (Peek(0) == '/' && Peek(1) == '/')
                {
                    while (_at < _text.Length && _text[_at] != '\n')
                    {
                        _at++;
                    }
                }
                else
                {
                    return;
                }
            }
        }

        private Token Next()
        {
            var c = _text[_at];
            if (IsDigit(c) || (c == '.' && IsDigit(Peek(1))))
            {
                return Number();
            }

            if (c is '"' or '\'' || StringPrefix() > 0)
            {
                return Quoted();
            }

            if (c == '_' || IsLetter(c))
            {
                return Word();
            }

            return c == '`' && QuotedName() is { } quoted ? quoted : Operator();
        }

        /// <summary>
        /// A backtick-quoted field name, as CEL writes one: letters, digits, <c>_ . - /</c> and spaces, at least one, between
        /// backticks; <c>null</c> when what follows the backtick isn't one, so the backtick is an unknown character.
        /// </summary>
        private Token? QuotedName()
        {
            var start = _at;
            var end = start + 1;
            while (end < _text.Length && IsQuotable(_text[end]))
            {
                end++;
            }

            if (end == start + 1 || end >= _text.Length || _text[end] != '`')
            {
                return null;
            }

            _at = end + 1;
            return new Token(TokenKind.QuotedName, new Span(start, _at), _text.Substring(start + 1, end - start - 1), null);
        }

        private Token Word()
        {
            var start = _at;
            while (_at < _text.Length && (_text[_at] == '_' || IsLetter(_text[_at]) || IsDigit(_text[_at])))
            {
                _at++;
            }

            var word = _text.Substring(start, _at - start);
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
            return new Token(kind, new Span(start, _at), word, literal);
        }

        private Token Operator()
        {
            var start = _at;
            var (kind, length) = (_text[_at], Peek(1)) switch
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
                _ => (TokenKind.Unknown, char.IsSurrogatePair(_text[_at], Peek(1)) ? 2 : 1),
            };
            _at += length;
            return new Token(kind, new Span(start, _at), kind == TokenKind.Unknown ? _text.Substring(start, length) : OperatorText(kind), null);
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

        private Token Number()
        {
            var start = _at;
            if (Peek(0) == '0' && Peek(1) is 'x' or 'X' && IsHex(Peek(2)))
            {
                _at += 2;
                while (IsHex(Peek(0)))
                {
                    _at++;
                }

                return Whole(start, start + 2, NumberStyles.AllowHexSpecifier);
            }

            Digits();
            var isDouble = false;
            if (Peek(0) == '.' && IsDigit(Peek(1)))
            {
                _at++;
                Digits();
                isDouble = true;
            }

            if (Peek(0) is 'e' or 'E' && (IsDigit(Peek(1)) || (Peek(1) is '+' or '-' && IsDigit(Peek(2)))))
            {
                _at += 2;
                Digits();
                isDouble = true;
            }

            if (!isDouble)
            {
                return Whole(start, start, NumberStyles.None);
            }

            var text = _text.Substring(start, _at - start);
            var token = new Token(TokenKind.DoubleLiteral, new Span(start, _at), text, null);
            // The text is ASCII digits, '.', 'e' and a sign, so it always reads; a runtime that refuses an overflowing
            // double (rather than giving infinity) is out of range too. '|' evaluates both: no branch is left untaken.
            var read = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number);
            if (!read | double.IsInfinity(number))
            {
                Diagnostics.Add(SyntaxErrors.DoubleTooLarge(source, token));
                return token;
            }

            return new Token(token.Kind, token.Span, token.Text, Value.Of(number));
        }

        /// <summary>An int or uint literal whose digits run from <paramref name="digits"/> to the cursor.</summary>
        private Token Whole(int start, int digits, NumberStyles style)
        {
            var isUint = Peek(0) is 'u' or 'U';
            var text = _text.Substring(digits, _at - digits);
            _at += isUint ? 1 : 0;
            var span = new Span(start, _at);
            var written = _text.Substring(start, _at - start);
            var fits = ulong.TryParse(text, style, CultureInfo.InvariantCulture, out var magnitude);
            if (isUint)
            {
                // Stryker disable once Conditional : a uint too large is refused with a diagnostic, so its token's value is never read
                var token = new Token(TokenKind.UintLiteral, span, written, fits ? Value.Of(magnitude) : null);
                if (!fits)
                {
                    Diagnostics.Add(SyntaxErrors.IntTooLarge(source, token, "uint", "18446744073709551615u"));
                }

                return token;
            }

            // An int above long.MaxValue has no literal value: only the parser, seeing a leading minus, can tell
            // whether it is the most negative int.
            return new Token(TokenKind.IntLiteral, span, written, fits && magnitude <= long.MaxValue ? Value.Of((long)magnitude) : null);
        }

        private void Digits()
        {
            while (IsDigit(Peek(0)))
            {
                _at++;
            }
        }

        /// <summary>The length of a string prefix (<c>r</c>, <c>b</c>, <c>rb</c>, <c>br</c>, any case) right before a quote, or 0.</summary>
        private int StringPrefix()
        {
            static bool Raw(char c) => c is 'r' or 'R';
            static bool Byte(char c) => c is 'b' or 'B';
            var (a, b) = (Peek(0), Peek(1));
            if (((Raw(a) && Byte(b)) || (Byte(a) && Raw(b))) && Peek(2) is '"' or '\'')
            {
                return 2;
            }

            return (Raw(a) || Byte(a)) && b is '"' or '\'' ? 1 : 0;
        }

        private Token Quoted()
        {
            var start = _at;
            var prefix = _text.Substring(_at, StringPrefix());
            var raw = prefix.IndexOf("r", StringComparison.OrdinalIgnoreCase) >= 0;
            var bytes = prefix.IndexOf("b", StringComparison.OrdinalIgnoreCase) >= 0;
            _at += prefix.Length;
            var quote = Peek(0) == Peek(1) && Peek(1) == Peek(2) ? new string(Peek(0), 3) : Peek(0).ToString();
            _at += quote.Length;

            var content = new Content(bytes);
            var closed = false;
            while (_at < _text.Length)
            {
                if (string.CompareOrdinal(_text, _at, quote, 0, quote.Length) == 0)
                {
                    _at += quote.Length;
                    closed = true;
                    break;
                }

                if (quote.Length == 1 && _text[_at] is '\n' or '\r')
                {
                    break;
                }

                if (_text[_at] == '\\' && !raw)
                {
                    Escape(content);
                    continue;
                }

                var length = char.IsSurrogatePair(_text[_at], Peek(1)) ? 2 : 1;
                content.Written(_text.Substring(_at, length));
                _at += length;
            }

            var kind = bytes ? TokenKind.BytesLiteral : TokenKind.StringLiteral;
            var span = new Span(start, _at);
            if (!closed)
            {
                Diagnostics.Add(SyntaxErrors.String(source, span, quote));
                return new Token(kind, span, _text.Substring(start, _at - start), null);
            }

            return new Token(kind, span, _text.Substring(start, _at - start), content.Value());
        }

        private void Escape(Content content)
        {
            var start = _at;
            _at++;
            var c = Peek(0);
            _at++;
            switch (c)
            {
                case 'a': content.Char('\a'); return;
                case 'b': content.Char('\b'); return;
                case 'f': content.Char('\f'); return;
                case 'n': content.Char('\n'); return;
                case 'r': content.Char('\r'); return;
                case 't': content.Char('\t'); return;
                case 'v': content.Char('\v'); return;
                case '\\' or '\'' or '"' or '`' or '?': content.Char(c); return;
                case 'x' or 'X' when Hex(2) is { } h: content.Unit(h); return;
                case 'u' when !content.IsBytes && Hex(4) is { } u && IsScalar(u): content.CodePoint(u); return;
                case 'U' when !content.IsBytes && Hex(8) is { } u && IsScalar(u): content.CodePoint(u); return;
                case >= '0' and <= '3' when Octal() is { } o: content.Unit(((c - '0') * 64) + o); return;
            }

            _at = Math.Min(_at, _text.Length);
            Diagnostics.Add(SyntaxErrors.Escape(source, new Span(start, _at), _text.Substring(start, _at - start)));
        }

        /// <summary>The next <paramref name="count"/> hex digits as a number, consumed; or <c>null</c>, consuming nothing.</summary>
        private int? Hex(int count)
        {
            if (_at + count > _text.Length || !int.TryParse(_text.Substring(_at, count), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var n))
            {
                return null;
            }

            _at += count;
            return n;
        }

        /// <summary>The two octal digits after the first of a <c>\ooo</c> escape, as a number, consumed.</summary>
        private int? Octal()
        {
            if (Peek(0) is not (>= '0' and <= '7') || Peek(1) is not (>= '0' and <= '7'))
            {
                return null;
            }

            var n = ((Peek(0) - '0') * 8) + (Peek(1) - '0');
            _at += 2;
            return n;
        }

        private static bool IsScalar(int codePoint) => codePoint is (>= 0 and < 0xD800) or (> 0xDFFF and <= 0x10FFFF);

        /// <summary>An ASCII digit: other Unicode digits (<c>\u0661</c>, <c>\uFF11</c>) start no number or name.</summary>

        private static bool IsHex(char c) => c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

        private char Peek(int ahead) => _at + ahead < _text.Length ? _text[_at + ahead] : '\0';
    }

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
                _ = _text.Append(c);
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
                _ = _text.Append((char)unit);
            }
        }

        /// <summary>A code point from <c>\u</c> or <c>\U</c>, which only strings allow.</summary>
        public void CodePoint(int codePoint) => _text.Append(char.ConvertFromUtf32(codePoint));

        public Value Value() => IsBytes ? Values.Value.OfBytes(_bytes) : Values.Value.Of(_text.ToString());
    }
}
