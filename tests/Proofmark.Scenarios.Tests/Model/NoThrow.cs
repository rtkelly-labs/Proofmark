using CsCheck;
using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Model;

/// <summary>
/// Errors are values: no public entry point throws, whatever text it is given, and every diagnostic points inside the
/// text it was given (CsCheck laws). Starting from valid texts (<see cref="Corpora"/>), every prefix and every
/// single-character delete is tried exhaustively where the corpus is small, and sampled where it is large; inserted
/// characters are sampled. A failure names the text and, for a sampled law, CsCheck's seed to repeat it.
/// </summary>
public sealed class NoThrow
{
    private static readonly Position LineStart = new(2, 3);
    private static readonly Position ExpressionStart = new(3, 5);

    private static readonly Gen<string> Text = Gen.OneOf(
            Gen.Const("──"), Gen.Const("──▶"), Gen.Const("─"), Gen.Const("▶"), Gen.Const("    "), Gen.Const(" "), Gen.Const(" "),
            Gen.Const("\n"), Gen.Const("\r\n"), Gen.Const("\t"), Gen.Const("("), Gen.Const(")"), Gen.Const("["), Gen.Const("]"),
            Gen.Const("{"), Gen.Const("}"), Gen.Const("\""), Gen.Const("'"), Gen.Const("\"\"\""), Gen.Const("|"), Gen.Const("\\"),
            Gen.Const("#"), Gen.Const("@"), Gen.Const(","), Gen.Const(":"), Gen.Const("="), Gen.Const("<"), Gen.Const(">"),
            Gen.Const("given"), Gen.Const("throws"), Gen.Const("runs"), Gen.Const("not called"), Gen.Const("await"), Gen.Const("x"),
            Gen.Const("f()"), Gen.Const("1"), Gen.Const("Feature:"), Gen.Const("Scenario:"), Gen.Const("Scenario Outline:"),
            Gen.Const("Examples:"), Gen.Const("Background:"), Gen.Const("Rule:"), Gen.Const("Given "), Gen.Const("When "),
            Gen.Const("Then "), Gen.Const("And "), Gen.Const("* "), Gen.Const("💳"))
        .Array[0, 24]
        .Select(static parts => string.Concat(parts));

    /// <summary>What a law inserts: a character the parsers treat specially, or any character at all.</summary>
    private static readonly Gen<char> Inserted = Gen.Frequency(
        (3, Gen.OneOf<char>('─', '▶', ' ', '\n', '\r', '\t', '(', ')', '[', ']', '{', '}', '"', '\'', '\\', '|', '#', '@', ',', ':', '<', '>', '=', '.', '/', '\u00A0', '\uD83D')),
        (1, Gen.Char));

    private enum Kind
    {
        Expression,
        ClaimLine,
        Feature,
    }

    [Fact]
    public void No_entry_point_throws_for_any_text() => Text.Sample(static text =>
    {
        var line = ClaimParser.ParseLine(text, new Position(2, 3));
        _ = line.Diagnostics.Select(static d => d.Render()).ToList();
        var block = ClaimParser.ParseBlock(text, new Position(2, 3), TestContext.Current.CancellationToken);
        _ = GherkinParser.Parse(text, TestContext.Current.CancellationToken);
        var steps = text.Replace("\n", "\n    ", StringComparison.Ordinal);
        var claims = block.Claims
            .Concat(ScenarioParser.Parse(text, TestContext.Current.CancellationToken).Claims)
            .Concat(ScenarioParser.Parse($"Feature: f\n  Scenario Outline: s\n    {steps}\n    Examples:\n      | x |\n      | 1 |\n", TestContext.Current.CancellationToken).Claims)
            .Concat(ScenarioParser.Parse($"Feature: f\n  Background:\n    {steps}\n  Scenario: s\n    When f()\n    Then 1\n", TestContext.Current.CancellationToken).Claims);
        foreach (var claim in claims)
        {
            _ = ClaimPrinter.TryPrintLine(claim, out _);
            _ = ClaimPrinter.TryPrintScenario(claim, out _);
        }
    }, iter: 2000);

    [Fact]
    public void Every_prefix_and_every_deletion_of_a_valid_expression_points_inside_its_text() =>
        Exhaustive(Corpora.Expressions, Kind.Expression);

    [Fact]
    public void Every_prefix_and_every_deletion_of_a_valid_claim_line_points_inside_its_text() =>
        Exhaustive(Corpora.ClaimLines, Kind.ClaimLine);

    [Fact]
    public void Every_prefix_and_every_deletion_of_a_valid_feature_points_inside_its_text() =>
        Exhaustive(Corpora.Features.Take(300), Kind.Feature);

    [Fact]
    public void A_prefix_or_deletion_of_a_Cucumber_feature_points_inside_its_text() =>
        Gen.Select(Gen.Int[0, Corpora.Cucumber.Count - 1], Gen.Double[0, 1], Gen.Bool).Sample(
            static (file, at, prefix) =>
            {
                var text = Corpora.Cucumber[file];
                var k = (int)(at * text.Length);
                Holds(prefix || text.Length == 0 ? text[..k] : text.Remove(Math.Min(k, text.Length - 1), 1), Kind.Feature);
            },
            iter: 1500);

    [Fact]
    public void An_inserted_character_anywhere_in_a_valid_text_points_inside_its_text() =>
        Gen.Select(Gen.Int[0, 2], Gen.Double[0, 1], Gen.Double[0, 1], Inserted).Sample(
            static (kind, pick, at, c) =>
            {
                var corpus = kind switch { 0 => Corpora.Expressions, 1 => Corpora.ClaimLines, _ => Corpora.Cucumber };
                var text = corpus[(int)(pick * (corpus.Count - 1))];
                Holds(text.Insert((int)(at * text.Length), c.ToString()), (Kind)kind);
            },
            iter: 4000);

    private static void Exhaustive(IEnumerable<string> corpus, Kind kind)
    {
        var count = 0;
        foreach (var text in corpus)
        {
            for (var k = 0; k <= text.Length; k++)
            {
                Holds(text[..k], kind);
                if (k < text.Length)
                {
                    Holds(text.Remove(k, 1), kind);
                }
            }

            count++;
        }

        Assert.True(count > 0, "the corpus is empty");
    }

    /// <summary>Runs every entry point for a kind of text; none throws, and each diagnostic lies inside the text.</summary>
    private static void Holds(string text, Kind kind)
    {
        try
        {
            switch (kind)
            {
                case Kind.Expression:
                    var source = new Source(text, ExpressionStart.Line, ExpressionStart.Column);
                    Inside(text, ExpressionStart, Lexer.Tokenize(source).Diagnostics);
                    foreach (var parsed in new[] { Parser.Parse(source), SpecParser.Parse(source), SpecParser.ParseDefinitionValue(source) })
                    {
                        Inside(text, ExpressionStart, parsed.Diagnostics);
                        if (parsed.Expression is { } tree)
                        {
                            _ = Printer.Print(tree);
                        }
                    }

                    break;
                case Kind.ClaimLine:
                    Inside(text, LineStart, ClaimParser.ParseLine(text, LineStart).Diagnostics);
                    Inside(text, LineStart, ClaimParser.ParseBlock(text, LineStart).Diagnostics);
                    break;
                default:
                    Inside(text, new Position(1, 1), GherkinParser.Parse(text).Diagnostics);
                    var scenarios = ScenarioParser.Parse(text);
                    Inside(text, new Position(1, 1), scenarios.Diagnostics);
                    foreach (var claim in scenarios.Claims)
                    {
                        _ = ClaimPrinter.TryPrintLine(claim, out _);
                    }

                    break;
            }
        }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException)
        {
            Assert.Fail($"{kind} entry points threw {e.GetType().Name} for {Quoted(text)}: {e.Message}");
        }
    }

    /// <summary>Each diagnostic's span lies within the text, and its position on one of the text's lines.</summary>
    private static void Inside(string text, Position start, IReadOnlyList<Diagnostic> diagnostics)
    {
        var lines = text.Split('\n');
        foreach (var d in diagnostics)
        {
            var index = d.Position.Line - start.Line;
            var first = index == 0 ? start.Column : 1;
            var inside = d.Span.Start >= 0 && d.Span.Start <= d.Span.End && d.Span.End <= text.Length
                && index >= 0 && index < lines.Length
                && d.Position.Column >= first && d.Position.Column <= first + lines[index].Length;
            Assert.True(inside, $"{d.Code} at {d.Position} (span {d.Span.Start}..{d.Span.End}) is outside {Quoted(text)}, which starts at {start}");
        }
    }

    private static string Quoted(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal) + "\"";
}
