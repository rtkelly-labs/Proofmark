using Proofmark.Expressions;
using Proofmark.Scenarios.Common;

namespace Proofmark.Scenarios;

/// <summary>Reads spec text as slice 1 expressions, with the scenario layer's own refusals.</summary>
internal static class ExpressionReader
{
    /// <summary>
    /// Parses <paramref name="text"/> as an expression at its host position. <c>await</c> and <c>async</c> are refused
    /// (PM0511), and prose such as <c>the card is declined</c> is named as prose (PM0602) rather than as a syntax slip.
    /// </summary>
    /// <param name="text">The located text.</param>
    /// <param name="diagnostics">Where refusals go.</param>
    /// <param name="parseText">The text to parse in its place, the same length: an outline step with its
    /// placeholders blanked, <c>&lt;x&gt;</c> ──▶ <c> x </c>.</param>
    /// <param name="definition">Whether this is a definition's value, which may be a lambda: <c>x => x + 1</c>.</param>
    /// <returns>The text, with its expression when it parsed.</returns>
    public static ClaimText Read(ClaimText text, List<Diagnostic> diagnostics, string parseText, bool definition = false)
    {
        var source = new Source(parseText, text.Position.Line, text.Position.Column);

        // Only a text that holds the word can hold the identifier, so most texts are lexed once, by the parser.
        var mayBeAsync = Strings.Contains(parseText, "await") || Strings.Contains(parseText, "async");
        foreach (var token in mayBeAsync ? Lexer.Tokenize(source).Tokens : [])
        {
            if (token is { Kind: TokenKind.Identifier, Text: "await" or "async" })
            {
                var plain = Strings.Replace(Strings.Replace(text.Text, "await ", ""), "async ", "");
                diagnostics.Add(new Diagnostic(
                    "PM0511",
                    $"Proofmark has no async: tasks are awaited for you; write {Strings.Quote(plain)}",
                    source,
                    token.Span));
                return text;
            }
        }

        var parsed = definition ? SpecParser.ParseDefinitionValue(source) : SpecParser.Parse(source);
        if (parsed.Expression is { } expression)
        {
            return text with { Expression = expression };
        }

        var tokens = Lexer.Tokenize(source).Tokens;
        if (tokens.Count > 2 && tokens[0].Kind == TokenKind.Identifier && tokens[1].Kind == TokenKind.Identifier)
        {
            diagnostics.Add(new Diagnostic(
                "PM0602",
                $"'{Strings.Quote(text.Text)}' is not an expression; Proofmark steps are expressions, " +
                "e.g. _payments.Charge(card, amount) == Err(Declined)",
                source,
                new Span(0, source.Text.Length)));
            return text;
        }

        foreach (var diagnostic in parsed.Diagnostics)
        {
            diagnostics.Add(diagnostic);
        }

        return text;
    }
}
