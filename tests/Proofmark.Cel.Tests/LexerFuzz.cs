using CsCheck;
using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

public sealed class LexerFuzz
{
    private static readonly Gen<string> Texts = Gen.Char.Array[0, 100].Select(static chars => new string(chars));

    [Fact]
    public void Arbitrary_text_lexes_with_spans_in_bounds_and_ordered_tokens()
        => Texts.Sample(
            static text =>
            {
                var lexed = Lexer.Tokenize(new Source(text));
                Assert.NotEmpty(lexed.Tokens);
                var previousEnd = 0;
                foreach (var token in lexed.Tokens)
                {
                    Assert.InRange(token.Span.Start, previousEnd, text.Length);
                    Assert.InRange(token.Span.End, token.Span.Start, text.Length);
                    previousEnd = token.Span.End;
                }

                Assert.Equal(TokenKind.End, lexed.Tokens[^1].Kind);
                Assert.All(lexed.Diagnostics, static d => Assert.NotEmpty(d.Render()));
            },
            iter: 3000);
}
