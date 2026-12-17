using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Scenarios;
using Proofmark.Values;

namespace Proofmark.Fuzz;

/// <summary>
/// The lexer and both front ends, strict CEL and the spec surface: no exception, every token and diagnostic span inside
/// the text, a parsed tree prints to text that parses back to the same tree and prints the same again, and the spec
/// surface reads every strict CEL text as strict CEL does; the evaluator runs every strict tree without throwing.
/// </summary>
internal static class ExpressionOracle
{
    private static readonly Position Hosted = new(7, 11);
    private static readonly Dictionary<string, Value> NoBindings = new(StringComparer.Ordinal);
    private const long StepLimit = 10_000;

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

        var strict = Parsed(text, Parser.Parse, "strict");
        var spec = Parsed(text, SpecParser.Parse, "spec");

        // The spec surface is a superset of strict CEL: every CEL text reads to the same tree, and a text strict CEL
        // refuses for anything but a spec form (PM0409, PM0410) is refused the same way.
        if (strict.Expression is { } tree)
        {
            OracleException.Require(tree.Equals(spec.Expression), "the spec surface reads a strict CEL text to the same tree", text);

            // The public evaluator gives a value or an error value for any parsed tree, never an exception, within its limit.
            _ = Evaluator.Evaluate(tree, NoBindings, StepLimit);
        }
        else if (strict.Diagnostics[0].Code is not ("PM0409" or "PM0410"))
        {
            OracleException.Require(
                spec.Diagnostics.Select(static d => d.ToString()).SequenceEqual(strict.Diagnostics.Select(static d => d.ToString())),
                "the spec surface refuses a non-CEL text as strict CEL does, unless the fault is a spec form",
                text,
                $"strict: {string.Join(" | ", strict.Diagnostics)}\nspec:   {string.Join(" | ", spec.Diagnostics)}");
        }
    }

    /// <summary>One front end's reading: diagnostics inside the text, unmoved by a host origin, and a stable print round trip.</summary>
    private static ParseResult Parsed(string text, Func<Source, ParseResult> parse, string mode)
    {
        var parsed = parse(new Source(text));
        foreach (var diagnostic in parsed.Diagnostics)
        {
            RequireSpan(diagnostic.Span, text, $"{mode} parser " + diagnostic.Code);
        }

        Positions.RequireInside(parsed.Diagnostics, text, new Position(1, 1), $"{mode} parser");
        OracleException.Require(parsed.Succeeded == (parsed.Diagnostics.Count == 0), "a text has a tree exactly when it has no diagnostics", text);

        var hosted = parse(new Source(text, Hosted.Line, Hosted.Column));
        Positions.RequireInside(hosted.Diagnostics, text, Hosted, $"hosted {mode} parser");
        OracleException.Require(
            hosted.Diagnostics.Select(static d => (d.Code, d.Span)).SequenceEqual(parsed.Diagnostics.Select(static d => (d.Code, d.Span))),
            "a host origin moves diagnostics without changing their codes or spans",
            text,
            $"alone:  {string.Join(" | ", parsed.Diagnostics)}\nhosted: {string.Join(" | ", hosted.Diagnostics)}");

        if (parsed.Expression is not { } tree)
        {
            return parsed;
        }

        var printed = Printer.Print(tree);
        var again = parse(new Source(printed));
        OracleException.Require(again.Succeeded, "a printed tree parses", text, $"printed: {OracleException.Quote(printed)}\n{string.Join("\n", again.Diagnostics.Select(static d => d.Render()))}");
        OracleException.Require(tree.Equals(again.Expression), "print then parse gives the same tree", text, $"printed: {OracleException.Quote(printed)}\nreprinted: {OracleException.Quote(Printer.Print(again.Expression!))}");
        OracleException.Require(string.Equals(Printer.Print(again.Expression!), printed, StringComparison.Ordinal), "printing is stable", text, $"printed: {OracleException.Quote(printed)}");
        return parsed;
    }

    private static void RequireSpan(Span span, string text, string what) =>
        OracleException.Require(span.Start >= 0 && span.Start <= span.End && span.End <= text.Length, $"{what} span {span} is outside a text of {text.Length}", text);
}
