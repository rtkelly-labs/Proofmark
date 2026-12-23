using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Proofmark.Claims;
using Proofmark.Expressions;
using Proofmark.Generator.Tests.Dogfood;
using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Samples;

/// <summary>
/// The samples' scoreboard: every claim line in the samples' doc comments, sample by sample, how it reads, whether it
/// passes, and whether it fails when altered (<see cref="SampleMutation"/>).
/// A claim kept in a pending block (<c>&lt;code lang="pending"&gt;</c>) is counted with the code it gets once opened, so
/// a sample can keep a claim the engine can't run yet. Every line is listed, keyed by its file and declaration, never
/// dropped. The pinned scoreboard is samples.ladder.txt, whose passing count eng/build.cs, target Samples, also holds the
/// packed run to; <c>PROOFMARK_UPDATE_SAMPLES=1</c> rewrites it.
/// </summary>
public sealed partial class SampleLadder
{
    /// <summary>A claim line of a sample: where it is, what it documents, its text, and whether it sits in a pending block.</summary>
    internal sealed record Line(string Sample, string Path, int Number, int Margin, string Declaration, string Text, bool Pending);

    [Fact]
    public void The_samples_build_clean_with_their_pending_blocks_closed() =>
        Assert.Equal([], SampleProjects.Generate(SampleProjects.Sources()).Diagnostics);

    [Fact]
    public async Task Every_sample_claim_is_counted_and_every_passing_one_fails_when_altered()
    {
        var sources = SampleProjects.Sources();
        var opened = SampleProjects.Generate(SampleProjects.Opened(sources));
        var outcomes = await opened.RunTests();
        var lines = sources.SelectMany(static s => Lines(s.Sample, s.Path, s.Text)).ToList();
        var codes = new Dictionary<(string, int), string>();
        foreach (var diagnostic in opened.Run.Diagnostics)
        {
            var span = diagnostic.Location.GetLineSpan();
            _ = codes.TryAdd((span.Path, span.StartLinePosition.Line + 1), $"{diagnostic.Id} {diagnostic.GetMessage(CultureInfo.InvariantCulture)}");
        }

        var verdicts = lines.ToDictionary(static l => l, l => codes.TryGetValue((l.Path, l.Number), out var code) ? code : Outcome(l, outcomes));
        var mutants = await Mutants(sources, lines.Where(l => !l.Pending && verdicts[l] == "passes").ToList());

        var text = new StringBuilder()
            .Append("# The samples' claims, rung by rung (SampleLadder; do not edit). A claim in a pending block is counted with\n")
            .Append("# the code it gets once opened; an altered claim has its outcome changed (SampleMutation).\n\n")
            .Append(Row("claim lines", lines.Count))
            .Append(Row("… passing", verdicts.Count(static v => !v.Key.Pending && v.Value == "passes")))
            .Append(Row("… refused (pending blocks)", verdicts.Count(static v => v.Key.Pending && v.Value != "passes")))
            .Append(Row("… failing as written", verdicts.Count(static v => !v.Key.Pending && v.Value != "passes")))
            .Append(Row("passing claims altered", mutants.Count))
            .Append(Row("… failing with PM0501", mutants.Count(static m => m.Refused is null && m.Failure is ClaimFailedException { Code: "PM0501" })))
            .Append(Row("… failing otherwise", mutants.Count(static m => m.Refused is null && m.Failure is not null and not ClaimFailedException { Code: "PM0501" })))
            .Append(Row("… refused by the engine", mutants.Count(static m => m.Refused is not null)))
            .Append(Row("… still passing", mutants.Count(static m => m.Refused is null && m.Failure is null)))
            .Append(Row("passing claims with no alteration", verdicts.Count(static v => !v.Key.Pending && v.Value == "passes") - mutants.Count))
            .Append('\n')
            .Append(CultureInfo.InvariantCulture, $"{"sample",-20}{"claims",8}{"pass",8}{"refused",9}  refused by code\n");
        foreach (var sample in SampleProjects.Names)
        {
            var mine = verdicts.Where(v => v.Key.Sample == sample).ToList();
            var refused = mine.Where(static v => v.Value != "passes").GroupBy(static v => Code(v.Value)).OrderBy(static g => g.Key, StringComparer.Ordinal);
            _ = text.Append(CultureInfo.InvariantCulture, $"{sample,-20}{mine.Count,8}{mine.Count(static v => v.Value == "passes"),8}{mine.Count(static v => v.Value != "passes"),9}  ")
                .Append(string.Join(", ", refused.Select(static g => $"{g.Key} {g.Count()}"))).Append('\n');
        }

        _ = text.Append("\n## passing, as written and altered\n");
        foreach (var line in lines.Where(l => verdicts[l] == "passes"))
        {
            var mutant = mutants.SingleOrDefault(m => m.Line == line);
            _ = text.Append(Key(line)).Append("\n    ").Append(line.Text).Append("\n    ")
                .Append(mutant is null ? "no alteration: the outcome holds no literal, name or exception to change"
                    : mutant.Refused is { } refused ? $"{mutant.Altered}: refused ({refused})"
                    : mutant.Failure?.Message ?? $"{mutant.Altered}: still passes")
                .Append('\n');
        }

        foreach (var group in lines.Where(l => verdicts[l] != "passes").GroupBy(l => Code(verdicts[l])).OrderBy(static g => g.Key, StringComparer.Ordinal))
        {
            _ = text.Append("\n## refused: ").Append(group.Key).Append(" (").Append(group.Count()).Append(")\n");
            foreach (var line in group)
            {
                _ = text.Append(Key(line)).Append(line.Pending ? " (pending)" : "").Append("\n    ").Append(line.Text).Append("\n    ").Append(verdicts[line]).Append('\n');
            }
        }

        Assert.All(lines.Where(static l => !l.Pending), l => Assert.True(verdicts[l] == "passes", $"{Key(l)}: {l.Text}: {verdicts[l]}"));
        // A pending claim that passes once opened belongs in its claims block, where the packed run counts it.
        Assert.All(lines.Where(static l => l.Pending), l => Assert.True(verdicts[l] != "passes", $"{Key(l)}: {l.Text} passes now; move it out of its pending block"));
        // An altered claim the engine refuses gives no test, so it is its own outcome, never "still passes": only the
        // refusals pinned in RefusedMutants, each with its code, are allowed, and a pinned one that changes is a failure.
        Assert.All(mutants.Where(static m => m.Refused is null), m => Assert.True(m.Failure is ClaimFailedException { Code: "PM0501" }, $"{Key(m.Line)}: {m.Altered}: {m.Failure?.Message ?? "still passes"}"));
        var refusedNow = mutants.Where(static m => m.Refused is not null).ToDictionary(static m => (SampleFile(m.Line), m.Line.Text), static m => Code(m.Refused!));
        Assert.Equal(RefusedMutants.OrderBy(static r => r.Key).ToList(), refusedNow.OrderBy(static r => r.Key).ToList());
        Pinned("samples.ladder.txt", text.ToString());
    }

    private static void Pinned(string name, string actual)
    {
        var path = Path.Combine(OwnDocs.Root, "tests", "Proofmark.Generator.Tests", "Samples", name);
        if (Environment.GetEnvironmentVariable("PROOFMARK_UPDATE_SAMPLES") == "1")
        {
            File.WriteAllText(path, actual);
            return;
        }

        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name)).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(expected, actual.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>
    /// The passing claims whose alteration the engine refuses with a PM code (so it gives no test), by sample file and
    /// claim text, with the code. Each is an engine follow-up; a new one, or one whose code changes, fails the ladder.
    /// </summary>
    private static readonly Dictionary<(string File, string Claim), string> RefusedMutants = [];

    /// <summary>
    /// A passing claim altered, and what its test gave (<see langword="null"/> when it still passed), or the engine's
    /// refusal (its code and message) when the altered claim gives no test.
    /// </summary>
    internal sealed record Mutant(Line Line, string Altered, Exception? Failure, string? Refused);

    /// <summary>Every passing claim altered at once (each claim is its own test), and what each altered test gave.</summary>
    private static async Task<List<Mutant>> Mutants(IReadOnlyList<(string Sample, string Path, string Text)> sources, List<Line> passing)
    {
        var altered = new Dictionary<(string, int), (Line Line, string Text)>();
        var changed = sources.Select(source =>
        {
            var text = source.Text.Split('\n');
            foreach (var line in passing.Where(l => l.Path == source.Path))
            {
                if (SampleMutation.Alter(line.Text, [.. passing.Where(l => l.Path == line.Path).Select(static l => l.Text)]) is { } after)
                {
                    text[line.Number - 1] = text[line.Number - 1][..line.Margin] + text[line.Number - 1][line.Margin..].Replace(line.Text, after, StringComparison.Ordinal);
                    altered[(line.Path, line.Number)] = (line, after);
                }
            }

            return (source.Sample, source.Path, string.Join('\n', text));
        }).ToList();
        var generated = SampleProjects.Generate(changed);
        var refusals = new Dictionary<(string, int), string>();
        foreach (var diagnostic in generated.Run.Diagnostics)
        {
            var span = diagnostic.Location.GetLineSpan();
            _ = refusals.TryAdd((span.Path, span.StartLinePosition.Line + 1), $"{diagnostic.Id} {diagnostic.GetMessage(CultureInfo.InvariantCulture)}");
        }

        var outcomes = await generated.RunTests();
        var failures = new Dictionary<(string, int), Exception?>();
        foreach (var (test, failure) in outcomes)
        {
            var at = Location().Match(failure?.StackTrace ?? "");
            var number = at.Success ? int.Parse(at.Groups[2].Value, CultureInfo.InvariantCulture) : Number(test);
            var key = at.Success ? (at.Groups[1].Value, number) : altered.Keys.SingleOrDefault(k => k.Item2 == number && Owner(test, k.Item1));
            failures[key] = failure;
        }

        return [.. altered.Values.Select(a => new Mutant(a.Line, a.Text, failures.GetValueOrDefault((a.Line.Path, a.Line.Number)), refusals.GetValueOrDefault((a.Line.Path, a.Line.Number))))];
    }

    /// <summary>What a line's test gave when nothing refused it: <c>passes</c>, its failure, or <c>not run</c>.</summary>
    private static string Outcome(Line line, IReadOnlyDictionary<string, Exception?> outcomes)
    {
        var test = outcomes.Keys.SingleOrDefault(k => Number(k) == line.Number && Owner(k, line.Path));
        return test is null ? "silent: no test and no PM code" : outcomes[test] is { } failure ? failure.Message : "passes";
    }

    private static int Number(string test) => int.Parse(test[(test.LastIndexOf("Line_", StringComparison.Ordinal) + 5)..], CultureInfo.InvariantCulture);

    /// <summary>Whether a generated test (<c>OrderFlow_Apply_Claims.Line_41</c>) documents a member of the file at <paramref name="path"/>.</summary>
    private static bool Owner(string test, string path) =>
        File.ReadAllText(path).Contains($" {test[..test.IndexOf('_', StringComparison.Ordinal)]}", StringComparison.Ordinal);

    /// <summary>The claim lines of a sample file: each line with an outcome arrow inside a claims or pending block.</summary>
    private static IEnumerable<Line> Lines(string sample, string path, string text)
    {
        var lines = text.Split('\n');
        var (open, pending) = (false, false);
        for (var i = 0; i < lines.Length; i++)
        {
            var doc = lines[i].IndexOf("///", StringComparison.Ordinal);
            var content = doc < 0 ? "" : lines[i][(doc + 3)..];
            if (open && content.Contains("</code>", StringComparison.Ordinal))
            {
                open = false;
            }
            else if (open && content.Contains(" --> ", StringComparison.Ordinal))
            {
                var file = Path.GetRelativePath(SampleProjects.Root, path).Replace('\\', '/');
                yield return new Line(sample, path, i + 1, doc + 4, $"{file}: {Declaration(lines, i)}", content.Trim(), pending);
            }
            else if (content.Trim() is "<code>" or "<code lang=\"claims\">" or SampleProjects.Pending)
            {
                (open, pending) = (true, content.Trim() == SampleProjects.Pending);
            }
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

    private static string Key(Line line) => line.Declaration;

    /// <summary>A line's sample file, relative to the samples folder: <c>Linq/Seq.cs</c>.</summary>
    private static string SampleFile(Line line) => Path.GetRelativePath(SampleProjects.Root, line.Path).Replace('\\', '/');

    /// <summary>A verdict's code: <c>PM0501</c>, or <c>silent</c> for a claim that gives no test and no code.</summary>
    private static string Code(string verdict) => verdict.Split(' ')[0].TrimEnd(':');

    private static string Row(string name, int count) => $"{name,-44}{count,6}\n";

    [GeneratedRegex(@"at Proofmark\.Claims\.\S+ in (.+):line (\d+)")]
    private static partial Regex Location();
}

/// <summary>
/// Alters a sample claim's outcome so it no longer holds: a literal as <see cref="ClaimMutation"/> alters it (in a value
/// or in a <c>f(..) runs</c> call); a bare name, such as <c>Paid</c>, as an outcome or a <c>runs</c> call's first
/// argument, becomes the first other bare name the file's claims give as an outcome; a <c>throws</c> names another
/// exception; <c>size(..)</c>, whose value an altered item would not change, becomes <c>size(..) + 1</c>; and a map has
/// its first value altered, never its key; <c>[]</c> becomes <c>[0]</c>; a CEL macro over a list is altered by
/// <see cref="Macro"/>.
/// <code>
/// "Pending -- Apply(Pay) --> Paid", [.. "--> Shipped"] --> "Pending -- Apply(Pay) --> Shipped"
/// "3 -- Run(n => false, wait) --> wait(200) runs" --> "3 -- Run(n => false, wait) --> wait(201) runs"
/// "0 -- DelayMs() --> throws ArgumentOutOfRangeException" --> "0 -- DelayMs() --> throws FormatException"
/// </code>
/// </summary>
internal static class SampleMutation
{
    /// <summary>The claim with its outcome altered, or <see langword="null"/> when there is nothing to alter.</summary>
    /// <param name="claim">The claim line.</param>
    /// <param name="file">Every claim line of its file, whose bare-name outcomes are the names a name can become.</param>
    public static string? Alter(string claim, IReadOnlyList<string> file)
    {
        if (ClaimParser.ParseLine(claim, new Position(1, 1)) is not { Diagnostics.Count: 0, Line: Claim { Then: [var then] } })
        {
            return null;
        }

        var (text, altered) = then switch
        {
            ThenValue { Text.Expression: IdentifierExpr name } value => (value.Text, Names(file).FirstOrDefault(n => n != name.Name)),
            ThenValue { Text.Expression: CallExpr { Function: "size" } } value => (value.Text, value.Text.Text + " + 1"),
            ThenValue { Text.Expression: ListExpr { Elements: [] } } value => (value.Text, "[0]"),
            ThenValue { Text.Expression: ComprehensionExpr } value => (value.Text, Macro(value.Text.Text)),
            ThenValue { Text.Expression: MapExpr { Entries: [var entry, ..] } } value => (value.Text, Entry(value.Text, entry.Value)),
            ThenValue value => (value.Text, ClaimMutation.Mutate(value.Text.Text)),
            ThenRuns runs => (runs.Call, ClaimMutation.Mutate(runs.Call.Text) ?? Renamed(runs.Call, file)),
            ThenThrows throws => (throws.Exception, throws.Exception.Text == "FormatException" ? "ArgumentException" : "FormatException"),
            _ => (null!, null),
        };
        return altered is null ? null : claim[..text.Span.Start] + altered + claim[text.Span.End..];
    }

    /// <summary>
    /// A CEL macro over a list altered: <c>exists</c> and <c>all</c> negated, <c>map</c> and <c>filter</c> with their
    /// list's first literal altered: <c>[1, 2].map(x, x * 2)</c> becomes <c>[2, 2].map(x, x * 2)</c>.
    /// </summary>
    private static string? Macro(string text)
    {
        var dot = text.IndexOf("].", StringComparison.Ordinal) + 1;
        return text[(dot + 1)..].StartsWith("exists(", StringComparison.Ordinal) || text[(dot + 1)..].StartsWith("all(", StringComparison.Ordinal)
            ? $"!{text}"
            : ClaimMutation.Mutate(text[..dot]) is { } list ? list + text[dot..] : null;
    }

    /// <summary>A map with its first value altered, not its key, which could then repeat another: <c>{3: 1}</c> becomes <c>{3: 2}</c>.</summary>
    private static string? Entry(ClaimText map, Expr value)
    {
        var at = Parser.Parse(map.Text).Expression is MapExpr { Entries: [var first, ..] } ? first.Value.Span : value.Span;
        return ClaimMutation.Mutate(map.Text[at.Start..at.End]) is { } altered ? map.Text[..at.Start] + altered + map.Text[at.End..] : null;
    }

    /// <summary>A <c>runs</c> call with its first bare-name argument renamed: <c>tell(Paid)</c> becomes <c>tell(Shipped)</c>.</summary>
    private static string? Renamed(ClaimText call, IReadOnlyList<string> file) =>
        Parser.Parse(call.Text).Expression is CallExpr { Arguments: var arguments } && arguments.OfType<IdentifierExpr>().FirstOrDefault() is { } name
            && Names(file).FirstOrDefault(n => n != name.Name) is { } other
            ? call.Text[..name.Span.Start] + other + call.Text[name.Span.End..]
            : null;

    /// <summary>The bare names a file's claims give as outcomes, in order, each once.</summary>
    private static IEnumerable<string> Names(IReadOnlyList<string> file) =>
        file.Select(static l => ClaimParser.ParseLine(l, new Position(1, 1)).Line)
            .OfType<Claim>()
            .Select(static c => c.Then is [ThenValue { Text.Expression: IdentifierExpr name }] ? name.Name : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal);
}
