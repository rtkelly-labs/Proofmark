using Proofmark.Expressions;

namespace Proofmark.Fuzz;

/// <summary>
/// The lexer and parser: no exception, every token and diagnostic span inside the text, and a parsed tree prints to
/// text that parses back to the same tree and prints the same again.
/// </summary>
internal static class ExpressionOracle
{
    private static readonly Position Hosted = new(7, 11);

    public static void Check(string text)
    {
        var lexed = Lexer.Tokenize(new Source(text));
        foreach (var token in lexed.Tokens)
        {
            RequireSpan(token.Span, text, $"token {token.Kind}");
        }

        foreach (var diagnostic in lexed.Diagnostics)
        {
            RequireSpan(diagnostic.Span, text, "lexer " + diagnostic.Code);
        }

        Positions.RequireInside(lexed.Diagnostics, text, new Position(1, 1), "lexer");

        var parsed = Parser.Parse(text);
        foreach (var diagnostic in parsed.Diagnostics)
        {
            RequireSpan(diagnostic.Span, text, "parser " + diagnostic.Code);
        }

        Positions.RequireInside(parsed.Diagnostics, text, new Position(1, 1), "parser");
        OracleException.Require(parsed.Succeeded == (parsed.Diagnostics.Count == 0), "a text has a tree exactly when it has no diagnostics", text);

        var hosted = Parser.Parse(new Source(text, Hosted.Line, Hosted.Column));
        Positions.RequireInside(hosted.Diagnostics, text, Hosted, "hosted parser");
        OracleException.Require(
            hosted.Diagnostics.Select(static d => (d.Code, d.Span)).SequenceEqual(parsed.Diagnostics.Select(static d => (d.Code, d.Span))),
            "a host origin moves diagnostics without changing their codes or spans",
            text,
            $"alone:  {string.Join(" | ", parsed.Diagnostics)}\nhosted: {string.Join(" | ", hosted.Diagnostics)}");

        if (parsed.Expression is not { } tree)
        {
            return;
        }

        var printed = Printer.Print(tree);
        var again = Parser.Parse(printed);
        OracleException.Require(again.Succeeded, "a printed tree parses", text, $"printed: {OracleException.Quote(printed)}\n{string.Join("\n", again.Diagnostics.Select(static d => d.Render()))}");
        OracleException.Require(tree.Equals(again.Expression), "print then parse gives the same tree", text, $"printed: {OracleException.Quote(printed)}\nreprinted: {OracleException.Quote(Printer.Print(again.Expression!))}");
        OracleException.Require(string.Equals(Printer.Print(again.Expression!), printed, StringComparison.Ordinal), "printing is stable", text, $"printed: {OracleException.Quote(printed)}");
    }

    private static void RequireSpan(Span span, string text, string what) =>
        OracleException.Require(span.Start >= 0 && span.Start <= span.End && span.End <= text.Length, $"{what} span {span} is outside a text of {text.Length}", text);
}
