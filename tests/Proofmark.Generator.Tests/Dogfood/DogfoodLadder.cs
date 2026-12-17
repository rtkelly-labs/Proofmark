using System.Text;
using System.Text.RegularExpressions;
using Proofmark.Generator.Tests.Parity;
using Xunit;

namespace Proofmark.Generator.Tests.Dogfood;

/// <summary>
/// Rung 8 (Spec/Evidence.md), counted rung by rung as <see cref="ParityLadder"/> counts Resultful: Proofmark's own claims,
/// how many run, pass, and fail when altered; the self claims' three verdicts; and the catalogue rows that run. Every
/// own claim and every self claim that a back end or conformance does not agree with is listed, never dropped. The
/// pinned count is dogfood.ladder.txt; <c>PROOFMARK_UPDATE_DOGFOOD=1</c> rewrites it.
/// </summary>
public sealed partial class DogfoodLadder
{
    [Fact]
    public async Task Every_own_claim_is_counted_and_every_disagreement_is_listed()
    {
        var sources = OwnDocs.CelSources();
        var arrowed = sources.Sum(static s => OwnClaims.BlockLines(s.Text.Split('\n')).Count(static l => l.Content.Contains(" --> ", StringComparison.Ordinal) || l.Content.Contains(" ──▶ ", StringComparison.Ordinal)));
        var outcomes = await OwnDocs.Generate(sources).RunTests();
        var mutants = await OwnClaims.Mutants();
        var self = SelfClaims.Verdicts();
        var errors = await File.ReadAllTextAsync(Path.Combine(OwnDocs.Root, "docs", "errors.md"), TestContext.Current.CancellationToken);

        var text = new StringBuilder()
            .Append("# Proofmark's own claims, rung by rung (DogfoodLadder; do not edit).\n")
            .Append("# Spec/Evidence.md rung 8; Spec/Sweep/Dogfooding L1-L4. An altered claim has its first literal changed.\n\n")
            .Append(Row("claim lines in Proofmark.Cel's read blocks", arrowed))
            .Append(Row("… on a member, run as tests", outcomes.Count))
            .Append(Row("… passing", outcomes.Count(static o => o.Value is null)))
            .Append(Row("… failing with PM0501 when altered", mutants.Count(static m => m.Failure is Testing.ClaimFailedException { Code: "PM0501" })))
            .Append(Row("self claims (Self/*.claims)", self.Count))
            .Append(Row("… the Evaluator agrees", self.Count(static v => v.Evaluator == SelfClaims.Agrees)))
            .Append(Row("… the lowered C# agrees", self.Count(static v => v.CSharp == SelfClaims.Agrees)))
            .Append(Row("… with a conformance twin", self.Count(static v => v.Twin != "none")))
            .Append(Row("… … whose value agrees", self.Count(static v => v.Twin == SelfClaims.Agrees)))
            .Append(Row("… failing when altered", self.Count(static v => v.Killed)))
            .Append(Row("catalogue rows (docs/errors.md)", CodeRow().Count(errors)))
            .Append(Row("… PM01-PM04", CoreRow().Count(errors)))
            // Cel.Tests' Catalogue runs every one but its Exempt row, PM0311 (a message with a placeholder, timed).
            .Append(Row("… … Example run to its Message (PM0311 exempt)", CoreRow().Count(errors) - 1));

        _ = text.Append("\n## own claims, as written and altered\n");
        foreach (var (mutant, failure) in mutants)
        {
            _ = text.Append(Path.GetRelativePath(OwnDocs.Root, mutant.File).Replace('\\', '/')).Append(':').Append(mutant.Line).Append('\n')
                .Append("    ").Append(mutant.Original).Append('\n')
                .Append("    ").Append(failure?.Message ?? $"{mutant.Altered}: still passes").Append('\n');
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

        ParityFiles.Pinned("Dogfood", "PROOFMARK_UPDATE_DOGFOOD", "dogfood.ladder.txt", text.ToString());
    }

    private static string Row(string name, int count) => $"{name,-44}{count,6}\n";

    [GeneratedRegex("^\\| PM\\d{4} \\|", RegexOptions.Multiline)]
    private static partial Regex CodeRow();

    [GeneratedRegex("^\\| PM0[1-4]\\d\\d \\|", RegexOptions.Multiline)]
    private static partial Regex CoreRow();
}
