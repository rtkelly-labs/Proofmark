using System.Text.RegularExpressions;
using Proofmark.Expressions;
using Proofmark.Generator.Tests.Binding;
using Proofmark.Scenarios;
using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Dogfood;

/// <summary>
/// Proofmark.Cel's doc claims bind, compile and pass (Spec/Sweep/Dogfooding, L1), and each one, its value altered by
/// <see cref="ClaimMutation"/>, fails with PM0501 at its own doc line (L4). eng/build.cs, target DocTests, runs the same
/// claims packed.
/// </summary>
public sealed partial class OwnClaims
{
    [Fact]
    public async Task Proofmark_Cel_s_doc_claims_bind_compile_and_pass()
    {
        var generated = OwnDocs.Generate(OwnDocs.CelSources());

        Assert.Equal([], generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.All(outcomes, o => Assert.True(o.Value is null, $"{o.Key}: {o.Value?.Message}"));
        Assert.Equal(
            ["Parser_Parse_Claims 3", "ValueOperations_Add_Claims 4", "ValueOperations_Subtract_Claims 1"],
            outcomes.Keys.GroupBy(static k => k[..k.IndexOf('.', StringComparison.Ordinal)]).Select(static g => $"{g.Key} {g.Count()}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Every_doc_claim_altered_fails_with_PM0501_at_its_line()
    {
        var killed = await Mutants();

        Assert.Equal(8, killed.Count);
        Assert.All(killed, k => Assert.True(k.Failure is ClaimFailedException { Code: "PM0501" } failure
            && failure.Message.StartsWith($"PM0501 {WalkingSkeleton.Printed(k.Mutant.Altered)} does not hold: it gave ", StringComparison.Ordinal),
            $"{k.Mutant.File}:{k.Mutant.Line}: {k.Failure?.Message ?? "still passes"}"));
    }

    /// <summary>A claim line of Proofmark.Cel's docs with its value altered: where it is, and the claim before and after.</summary>
    internal sealed record Mutant(string File, int Line, string Original, string Altered);

    /// <summary>
    /// Every claim line in a claims block of Proofmark.Cel's sources, altered at once (each claim is its own test), and
    /// what each generated test gave: <see langword="null"/> when the altered claim still passed. Only tests that ran are
    /// listed; a type's block is a legend, so its lines are altered but never run.
    /// </summary>
    internal static async Task<List<(string Test, Mutant Mutant, Exception? Failure)>> Mutants()
    {
        var mutants = new List<Mutant>();
        var sources = OwnDocs.CelSources().Select(source => (source.Path, Text: Alter(source.Path, source.Text, mutants))).ToList();
        var outcomes = await OwnDocs.Generate(sources).RunTests();
        return
        [
            .. outcomes.Select(o =>
            {
                var at = Location().Match(o.Value?.StackTrace ?? "");
                var line = at.Success ? int.Parse(at.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
                var mutant = mutants.SingleOrDefault(m => m.File == at.Groups[1].Value && m.Line == line)
                    ?? new Mutant(o.Key, 0, "", "");
                return (o.Key, mutant, o.Value);
            }).OrderBy(static k => k.mutant.File, StringComparer.Ordinal).ThenBy(static k => k.mutant.Line),
        ];
    }

    /// <summary>The file's text with every claim line in a claims block altered; each one is added to <paramref name="mutants"/>.</summary>
    private static string Alter(string path, string text, List<Mutant> mutants)
    {
        var lines = text.Split('\n');
        foreach (var (i, margin, content) in BlockLines(lines))
        {
            if (ClaimParser.ParseLine(content, new Position(i + 1, margin + 1)) is not { Diagnostics.Count: 0, Line: Claim { Then: [ThenValue then] } }
                || ClaimMutation.Mutate(then.Text.Text) is not { } altered)
            {
                continue;
            }

            lines[i] = lines[i][..(margin + then.Text.Span.Start)] + altered + lines[i][(margin + then.Text.Span.End)..];
            mutants.Add(new Mutant(path, i + 1, content.Trim(), lines[i][margin..].Trim()));
        }

        return string.Join('\n', lines);
    }

    /// <summary>
    /// The doc lines inside the <c>&lt;code&gt;</c> blocks the generator reads as claims (no <c>lang</c>, or
    /// <c>lang="claims"</c>), each with its index and where its text starts after <c>///</c>.
    /// </summary>
    internal static IEnumerable<(int Index, int Margin, string Content)> BlockLines(string[] lines)
    {
        var open = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var doc = lines[i].IndexOf("///", StringComparison.Ordinal);
            var content = doc < 0 ? "" : lines[i][(doc + 3)..];
            if (open && !content.Contains("</code>", StringComparison.Ordinal))
            {
                yield return (i, doc + 3, content);
            }

            open = open ? !content.Contains("</code>", StringComparison.Ordinal) : content.Trim() is "<code>" or "<code lang=\"claims\">";
        }
    }

    [GeneratedRegex(@"at Proofmark\.Claims\.\S+ in (.+):line (\d+)")]
    private static partial Regex Location();
}
