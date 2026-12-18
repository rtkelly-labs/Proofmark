using System.Text;
using Proofmark.Generator.Binding;
using Xunit;

namespace Proofmark.Generator.Tests.Parity;

/// <summary>
/// Parity, typed variant (a use case, not a Resultful change): the resultful.claims lines that never say a type (PM0527)
/// rewritten with explicit types, and run again. Each rewrite, in resultful.typed.claims, keeps what the line asserts and
/// says the type it means: a typed input (<c>Some(1)</c>, <c>[1]</c>) where one fits, otherwise a typed tag the consumer
/// registers (<c>NoneInt</c>, <c>NoInts</c>, <c>FailInt(["sold out"])</c>), as Resultful would if it switched. Resultful
/// is never changed. Every rewritten line is listed with what it gives now and, when still refused, whether it needs a
/// Resultful doc change or an engine change. The pinned count is resultful.typed.txt; <c>PROOFMARK_UPDATE_PARITY=1</c>
/// rewrites it.
/// </summary>
public sealed class ParityTyped
{
    private const string TypedTags = """

        namespace Corpus
        {
            /// <summary>Typed tags: the Option, list and Result values Resultful's claims leave untyped, each of one closed type.</summary>
            public static class TypedTags
            {
                public static Resultful.Option<int> NoneInt => Resultful.Option<int>.None;

                public static Resultful.Option<string> NoneString => Resultful.Option<string>.None;

                public static Resultful.Option<Resultful.Option<int>> NoneNested => Resultful.Option<Resultful.Option<int>>.None;

                public static int[] NoInts => [];

                public static Resultful.Option<int>[] NoOptions => [];

                public static Resultful.Result<int>[] NoResults => [];

                public static Resultful.Result<int, string>[] NoResultsOfString => [];

                public static string? NoString => null;

                public static Resultful.Result<int> FailInt(params string[] errors) => Resultful.Result.Fail<int>(errors);

                public static Resultful.Result<int, string> FailIntOf(string error) => error;

                public static Resultful.Result<int, string> OkIntOf(int value) => value;

                public static Resultful.VoidResult<string> OkOf => Resultful.Result.Ok<string>();
            }
        }
        """;

    private static readonly string Registration = ParityCorpus.Registration.Replace(
        "typeof(Corpus.ResultfulTags))]",
        "typeof(Corpus.ResultfulTags), typeof(Corpus.TypedTags))]",
        StringComparison.Ordinal) + TypedTags;

    /// <summary>The typed rewrites, by line of resultful.claims: <c>line: rewritten claim</c>.</summary>
    private static Dictionary<int, string> Rewrites() =>
        File.ReadAllLines(Path.Combine(ParityCorpus.Folder, "resultful.typed.claims"))
            .Where(static l => l is not ("" or ['#', ..]))
            .ToDictionary(
                static l => int.Parse(l[..l.IndexOf(':', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture),
                static l => l[(l.IndexOf(':', StringComparison.Ordinal) + 2)..]);

    [Fact]
    public async Task The_lines_that_never_say_a_type_rewritten_with_types_are_run_again()
    {
        var before = await ParityCorpus.RunCorpus();
        var open = before.Diagnostics.Where(static d => d.Id == ClaimDiagnostics.UnfixedType).Select(static d => d.Spot.Line).ToHashSet();
        var rewrites = Rewrites();
        var after = await ParityCorpus.RunCorpus((line, text) => rewrites.TryGetValue(line, out var typed) ? typed : text, Registration);
        var lines = ParityCorpus.Arrowed();

        var verdicts = open.Order().ToDictionary(static l => l, l => Verdict(l, after));
        var text = new StringBuilder()
            .Append("# Resultful's claim lines that never say a type (PM0527), rewritten with types in resultful.typed.claims and run\n")
            .Append("# again (ParityTyped; do not edit). Resultful is unchanged; the typed tags are the consumer's registration.\n\n")
            .Append(Row("lines that never say a type", open.Count))
            .Append(Row("… rewritten with types", open.Count(rewrites.ContainsKey)))
            .Append(Row("… passing", verdicts.Count(static v => v.Value == "passes")))
            .Append(Row("… still refused", verdicts.Count(static v => v.Value != "passes")));
        foreach (var group in verdicts.Where(static v => v.Value != "passes").GroupBy(static v => Needs(v.Value)).OrderBy(static g => g.Key, StringComparer.Ordinal))
        {
            _ = text.Append(Row($"… … {group.Key}", group.Count()));
        }

        foreach (var group in verdicts.Where(static v => v.Value != "passes").GroupBy(static v => Needs(v.Value)).OrderBy(static g => g.Key, StringComparer.Ordinal))
        {
            _ = text.Append("\n## still refused, ").Append(group.Key).Append(" (").Append(group.Count()).Append(")\n");
            foreach (var (line, verdict) in group)
            {
                _ = text.Append(line).Append(": ").Append(lines[line]).Append("\n    ")
                    .Append(rewrites.GetValueOrDefault(line, "(not rewritten)")).Append("\n    ").Append(Shorten(verdict)).Append('\n');
            }
        }

        _ = text.Append("\n## passing once typed\n");
        foreach (var (line, _) in verdicts.Where(static v => v.Value == "passes"))
        {
            _ = text.Append(line).Append(": ").Append(lines[line]).Append("\n    ").Append(rewrites[line]).Append('\n');
        }

        var regressed = before.Ran.Where(r => r.Value is null && !open.Contains(r.Key) && after.Ran.GetValueOrDefault(r.Key, new InvalidOperationException("not run")) is not null).Select(static r => r.Key).ToList();
        Assert.Equal([], regressed);
        Assert.Equal([], rewrites.Keys.Where(l => !open.Contains(l)).Order());
        ParityFiles.Pinned("resultful.typed.txt", text.ToString());
    }

    /// <summary>What a line gives in a run: <c>passes</c>, or its first diagnostic or failure.</summary>
    private static string Verdict(int line, ParityCorpus.CorpusRun run) =>
        run.Diagnostics.FirstOrDefault(d => d.Spot.Line == line) is { } diagnostic ? $"{diagnostic.Id} {diagnostic.Message}"
        : run.Ran.TryGetValue(line, out var thrown) ? thrown is null ? "passes" : thrown.Message
        : "not run";

    /// <summary>
    /// What a still-refused typed line needs, by its code and the kind of reason:
    /// <list type="bullet">
    /// <item>PM0527 again: no typed input or tag this variant has closes the type (a bare <c>Ok</c> of an unnamed error
    /// type, a tuple from <c>Plus</c>), so the doc must say it: a Resultful doc change.</item>
    /// <item>A type parameter only the result names (<c>Cast&lt;TCast&gt;()</c>): no notation names a type argument.</item>
    /// <item>A constraint the doc's own values don't meet (<c>Reduce()</c> on ints needs <c>IPlus</c>): a Resultful doc change.</item>
    /// <item>A Resultful value compared without a projection: the generic projections slice.</item>
    /// <item>Async lambdas at overloaded task delegates: the engine's.</item>
    /// <item>Other PM0524: a task-valued input the agreed rewrite dropped (task of x → x), or a lambda body (<c>x => Ok</c>)
    /// this variant leaves untyped: the engine's, or a finer rewrite.</item>
    /// </list>
    /// </summary>
    private static string Needs(string verdict) => verdict switch
    {
        ['P', 'M', '0', '5', '2', '7', ..] => "needs a Resultful doc change: say the type (PM0527)",
        _ when verdict.Contains("cannot be inferred from the usage", StringComparison.Ordinal) => "needs a notation decision: name a type argument (PM0524)",
        _ when verdict.Contains("cannot be used as type parameter", StringComparison.Ordinal) => "needs a Resultful doc change: values meeting the constraint (PM0524)",
        _ when verdict.Contains("it gave Resultful.", StringComparison.Ordinal) => "needs an engine change: generic projections (PM0501)",
        _ when verdict.Contains("Cannot convert async lambda", StringComparison.Ordinal) => "needs an engine change: async lambdas at overloaded task delegates (PM0524)",
        ['P', 'M', '0', '5', '2', '4', ..] => "needs an engine change or a finer rewrite: task values, untyped lambda bodies (PM0524)",
        _ => $"needs an engine change ({verdict.Split(' ')[0]})",
    };

    private static string Shorten(string message) => message.Length > 240 ? message[..240] + "…" : message;

    private static string Row(string name, int count) => $"{name,-80}{count,6}\n";
}
