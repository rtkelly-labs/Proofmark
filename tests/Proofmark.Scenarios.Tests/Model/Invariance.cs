using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;
using Proofmark.Scenarios.Tests.Gherkin;
using Xunit;

namespace Proofmark.Scenarios.Tests.Model;

/// <summary>
/// Metamorphic laws over the valid corpora (<see cref="Corpora"/>): an edit that only moves or adds layout leaves the
/// parse meaning the same. Each law tries every place the edit can go, so a failure names the text and the place.
/// <code>
/// "f(a, b)"  ── a space or a line break between two tokens  ──▶ prints as f(a, b)
/// "a ── f()" ── spaces before an arrow (aligning a table)   ──▶ the same claim
/// a feature  ── a comment or blank line, CRLF, trailing tabs ──▶ the same claims
/// </code>
/// </summary>
public sealed class Invariance
{
    [Fact]
    public void Layout_between_two_tokens_leaves_an_expression_unchanged()
    {
        foreach (var text in Corpora.Expressions)
        {
            var printed = Printed(text);
            var tokens = Lexer.Tokenize(new Source(text)).Tokens;
            for (var i = 0; i + 1 < tokens.Count; i++)
            {
                foreach (var layout in (string[])[" ", "\n", "\t", " // a comment\n"])
                {
                    var edited = text.Insert(tokens[i].Span.End, layout);
                    Assert.True(Printed(edited) == printed, $"{Quoted(edited)} prints as {Printed(edited)}, but {Quoted(text)} as {printed}");
                }
            }
        }
    }

    [Fact]
    public void Spaces_before_an_arrow_leave_a_claim_line_unchanged()
    {
        foreach (var line in Corpora.ClaimLines.Where(static l => !l.Contains('"', StringComparison.Ordinal) && !l.Contains('\'', StringComparison.Ordinal)))
        {
            var meaning = MeaningOfLine(line);
            for (var at = line.IndexOf("──", StringComparison.Ordinal); at >= 0; at = line.IndexOf("──", at + 2, StringComparison.Ordinal))
            {
                var edited = line.Insert(at, "   ");
                Assert.True(MeaningOfLine(edited) == meaning, $"{Quoted(edited)} means {MeaningOfLine(edited)}, but {Quoted(line)} means {meaning}");
            }
        }
    }

    [Fact]
    public void A_comment_or_blank_line_crlf_or_trailing_space_leaves_a_feature_unchanged()
    {
        foreach (var feature in Corpora.Features)
        {
            var meaning = MeaningOfFeature(feature);
            var lines = feature.Split('\n');
            var edits = Enumerable.Range(1, lines.Length - 1)
                .SelectMany(k => new[] { Splice(lines, k, "  # a comment"), Splice(lines, k, ""), Splice(lines, k, "   ") })
                .Append(feature.Replace("\n", "\r\n", StringComparison.Ordinal))
                .Append(string.Join("\n", lines.Select(static l => l + " \t")));
            foreach (var edited in edits)
            {
                Assert.True(MeaningOfFeature(edited) == meaning, $"{Quoted(edited)} means {MeaningOfFeature(edited)}, but {Quoted(feature)} means {meaning}");
            }
        }
    }

    [Fact]
    public void Crlf_line_ends_leave_a_Cucumber_feature_unchanged()
    {
        foreach (var feature in Corpora.Cucumber.Select(static f => f.Replace("\r\n", "\n", StringComparison.Ordinal)))
        {
            var lf = GherkinParser.Parse(feature, TestContext.Current.CancellationToken);
            var crlf = GherkinParser.Parse(feature.Replace("\n", "\r\n", StringComparison.Ordinal), TestContext.Current.CancellationToken);

            Assert.Equal(lf.Diagnostics.Select(static d => d.ToString()), crlf.Diagnostics.Select(static d => d.ToString()));
            Assert.Equal(CucumberData.Tree(lf.Document), CucumberData.Tree(crlf.Document));
        }
    }

    private static string Printed(string text) =>
        SpecParser.Parse(text) is { Expression: { } tree, Diagnostics.Count: 0 } ? Printer.Print(tree) : "(does not parse)";

    private static string MeaningOfLine(string line) =>
        ClaimParser.ParseLine(line, new Position(1, 1)) is { Line: Claim claim, Diagnostics.Count: 0 } ? Meaning.Of(claim) : "(does not read)";

    private static string MeaningOfFeature(string feature) =>
        ScenarioParser.Parse(feature) is { Diagnostics.Count: 0 } result ? string.Join(" | ", result.Claims.Select(Meaning.Of)) : "(does not read)";

    private static string Splice(string[] lines, int at, string line) => string.Join("\n", lines.Take(at).Append(line).Concat(lines.Skip(at)));

    private static string Quoted(string text) =>
        "\"" + text.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
}
