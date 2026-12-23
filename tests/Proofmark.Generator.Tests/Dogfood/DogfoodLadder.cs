using System.Text;
using Proofmark.Expressions;
using Proofmark.Scenarios;
using Xunit;

namespace Proofmark.Generator.Tests.Dogfood;

/// <summary>
/// Rung 8 (Spec/Evidence.md), counted rung by rung: every claim line in
/// the blocks the generator reads in Proofmark.Cel's sources, how it reads, whether it runs, passes, and fails when
/// altered; and the self claims' three verdicts. Every line is listed with its reading, never dropped, keyed by its test
/// or the declaration it documents rather than its line number, so an unrelated doc edit doesn't move it. The pinned
/// count is dogfood.ladder.txt; <c>PROOFMARK_UPDATE_DOGFOOD=1</c> rewrites it.
/// </summary>
public sealed class DogfoodLadder
{
    [Fact]
    public async Task Every_own_claim_is_counted_and_every_disagreement_is_listed()
    {
        var sources = OwnDocs.CelSources();
        var outcomes = await OwnDocs.Generate(sources).RunTests();
        var mutants = await OwnClaims.Mutants();
        var run = mutants.Select(static m => (m.Mutant.File, m.Mutant.Line)).ToHashSet();
        var lines = sources.SelectMany(source => Readings(source.Path, source.Text, run)).ToList();
        var self = SelfClaims.Verdicts();

        var text = new StringBuilder()
            .Append("# Proofmark's own claims, rung by rung (DogfoodLadder; do not edit).\n")
            .Append("# Spec/Evidence.md rung 8; Spec/Sweep/Dogfooding L1-L4. An altered claim has its first literal changed.\n\n")
            .Append(Row("claim lines in Proofmark.Cel's read blocks", lines.Count))
            .Append(Row("… parsed cleanly as claims", lines.Count(static l => l.Reading is "run" or "not run")))
            .Append(Row("… refused by ClaimParser", lines.Count(static l => l.Reading.StartsWith("refused", StringComparison.Ordinal))))
            .Append(Row("… read as prose", lines.Count(static l => l.Reading == "prose")))
            .Append(Row("… run as tests", outcomes.Count))
            .Append(Row("… passing", outcomes.Count(static o => o.Value is null)))
            .Append(Row("… failing with PM0501 when altered", mutants.Count(static m => m.Failure is Testing.ClaimFailedException { Code: "PM0501" })))
            .Append(Row("self claims (Self/*.claims)", self.Count))
            .Append(Row("… the Evaluator agrees", self.Count(static v => v.Evaluator == SelfClaims.Agrees)))
            .Append(Row("… the lowered C# agrees", self.Count(static v => v.CSharp == SelfClaims.Agrees)))
            .Append(Row("… with a conformance twin", self.Count(static v => v.Twin != "none")))
            .Append(Row("… … whose value agrees", self.Count(static v => v.Twin == SelfClaims.Agrees)))
            .Append(Row("… unequal to the Evaluator when altered", self.Count(static v => v.Killed)));

        _ = text.Append("\n## run as tests, as written and altered\n");
        foreach (var (test, mutant, failure) in mutants)
        {
            _ = text.Append(test[..test.IndexOf('.', StringComparison.Ordinal)]).Append('\n')
                .Append("    ").Append(mutant.Original).Append('\n')
                .Append("    ").Append(failure?.Message ?? $"{mutant.Altered}: still passes").Append('\n');
        }

        foreach (var group in lines.Where(static l => l.Reading != "run").GroupBy(static l => l.Reading).OrderBy(static g => g.Key, StringComparer.Ordinal))
        {
            _ = text.Append("\n## ").Append(group.Key).Append(" (").Append(group.Count()).Append(")\n");
            foreach (var declaration in group.GroupBy(static l => l.Declaration))
            {
                _ = text.Append(declaration.Key).Append('\n');
                foreach (var line in declaration)
                {
                    _ = text.Append("    ").Append(line.Text).Append('\n');
                }
            }
        }

        foreach (var group in self.Where(static v => v.CSharp != SelfClaims.Agrees).GroupBy(static v => v.CSharp))
        {
            _ = text.Append("\n## self claims the lowered C# gives as: ").Append(group.Key).Append(" (").Append(group.Count()).Append(")\n");
            foreach (var verdict in group)
            {
                _ = text.Append("    ").Append(verdict.Text).Append('\n');
                if (verdict.Failure is { } failure)
                {
                    _ = text.Append("        ").Append(failure).Append('\n');
                }
            }
        }

        _ = text.Append("\n## self claims with a conformance twin\n");
        foreach (var verdict in self.Where(static v => v.Twin != "none"))
        {
            _ = text.Append("    ").Append(verdict.Text).Append("    (").Append(verdict.Twin).Append(")\n");
        }

        Pinned("dogfood.ladder.txt", text.ToString());
    }

    private static void Pinned(string name, string actual)
    {
        var path = Path.Combine(OwnDocs.Root, "tests", "Proofmark.Generator.Tests", "Dogfood", name);
        if (Environment.GetEnvironmentVariable("PROOFMARK_UPDATE_DOGFOOD") == "1")
        {
            File.WriteAllText(path, actual);
            return;
        }

        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Dogfood", name)).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(expected, actual.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>
    /// Each line with an outcome arrow in a read block of one file: its text, the declaration the block documents, and
    /// how it reads: <c>run</c>, <c>not run</c> (parsed, but on a type, whose block is a legend), <c>prose</c>, or
    /// <c>refused: code message</c>.
    /// </summary>
    private static IEnumerable<(string Text, string Declaration, string Reading)> Readings(string path, string text, HashSet<(string, int)> run)
    {
        var lines = text.Split('\n');
        foreach (var (i, margin, content) in OwnClaims.BlockLines(lines))
        {
            if (!content.Contains(" --> ", StringComparison.Ordinal) && !content.Contains(" ──▶ ", StringComparison.Ordinal))
            {
                continue;
            }

            var read = ClaimParser.ParseLine(content, new Position(i + 1, margin + 1));
            var reading = read.Diagnostics.Count > 0 ? $"refused: {read.Diagnostics[0]}"
                : read.Line is not Claim ? "prose"
                : run.Contains((path, i + 1)) ? "run"
                : "not run";
            var file = Path.GetRelativePath(OwnDocs.Root, path).Replace('\\', '/');
            yield return (content.Trim(), $"{file}: {Declaration(lines, i)}", reading);
        }
    }

    /// <summary>The declaration a doc line belongs to: the first line after the comment that is not a doc line or an attribute.</summary>
    private static string Declaration(string[] lines, int index)
    {
        var next = index;
        while (next < lines.Length && lines[next].TrimStart() is ['/', '/', '/', ..] or ['[', ..])
        {
            next++;
        }

        return next < lines.Length ? lines[next].Trim() : "";
    }

    private static string Row(string name, int count) => $"{name,-44}{count,6}\n";
}
