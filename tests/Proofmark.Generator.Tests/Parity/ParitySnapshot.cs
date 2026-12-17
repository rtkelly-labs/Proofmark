using System.Text;
using Xunit;
using static Proofmark.Generator.Tests.Parity.ResultfulRewrite;

namespace Proofmark.Generator.Tests.Parity;

/// <summary>
/// Parity, snapshot half: Resultful's 1169 claim lines at the pinned commit (resultful.raw.claims, written by
/// eng/parity/snapshot.cs) go through the agreed rewrite, and the result is pinned in resultful.claims. Every line keeps
/// its place, and every line the table gives no verdict for is listed in resultful.unresolved.txt. With
/// <c>PROOFMARK_UPDATE_PARITY=1</c> the suite rewrites the pinned files instead of comparing them.
/// </summary>
public sealed partial class ParitySnapshot
{
    private const int ClaimLines = 1169;

    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Parity");

    private static readonly bool Update = Environment.GetEnvironmentVariable("PROOFMARK_UPDATE_PARITY") == "1";

    private static List<(string DocId, List<string> Lines)> Read(string file)
    {
        var members = new List<(string, List<string>)>();
        foreach (var line in File.ReadAllLines(Path.Combine(Folder, file)).Where(l => l is not ("" or ['#', ..])))
        {
            if (line.StartsWith("    ", StringComparison.Ordinal))
            {
                members[^1].Item2.Add(line[4..]);
            }
            else
            {
                members.Add((line, []));
            }
        }

        return members;
    }

    private const string ReturnsNothing = " (returns nothing)";

    private static readonly Lazy<List<(string DocId, List<(string Raw, Result Rewritten)> Lines)>> Rewritten = new(() =>
        [.. Read("resultful.raw.claims").Select(m =>
        {
            var docId = m.DocId.Replace(ReturnsNothing, "", StringComparison.Ordinal);
            var nothing = m.DocId.EndsWith(ReturnsNothing, StringComparison.Ordinal);
            return (docId, m.Lines.Select(l => (l, Line(l, NamesWithSpaces(m.Lines), IsConversion(docId), nothing))).ToList());
        })]);

    // The old grammar's words and marks; none may survive in a rewritten claim outside its note.
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(await|async|task|new)\b|Unit\.Value|null!|\b(Ok|Fail|Some|T0|T1) [^-]")]
    private static partial System.Text.RegularExpressions.Regex OldGrammar();

    [System.Text.RegularExpressions.GeneratedRegex(@"\s{4,}")]
    private static partial System.Text.RegularExpressions.Regex NoteStart();

    private static bool IsConversion(string docId) =>
        docId.Contains(".op_Implicit(", StringComparison.Ordinal) || docId.Contains(".op_Explicit(", StringComparison.Ordinal);

    private static void Pinned(string file, string text)
    {
        var path = Path.Combine(Folder, file);
        if (Update)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "../../../Parity", file), text);
            return;
        }

        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), text);
    }

    [Fact]
    public void The_snapshot_holds_every_claim_line()
    {
        var raw = Read("resultful.raw.claims");

        Assert.Equal(ClaimLines, raw.Sum(m => m.Lines.Count(l => l.Contains(RawArrow, StringComparison.Ordinal))));
        Assert.Equal(raw.Count, raw.Select(m => m.DocId).Distinct().Count());
    }

    [Fact]
    public void No_old_grammar_survives_outside_notes_and_prose()
    {
        // Lines listed without a verdict keep what the table doesn't rule on (a bare task); every other line is clean.
        var survivors = Rewritten.Value.SelectMany(m => m.Lines)
            .Where(l => l.Rewritten.NoVerdicts.Count == 0)
            .Where(l => l.Rewritten.Text.Contains(Arrow, StringComparison.Ordinal) || l.Rewritten.Text.Contains(" = ", StringComparison.Ordinal))
            .Select(l => l.Rewritten.Text.Split(Arrow) is var sides && sides.Length == 2
                ? sides[0] + Arrow + NoteStart().Split(sides[1].Trim())[0]
                : l.Rewritten.Text)
            .Where(code => OldGrammar().IsMatch(code))
            .ToList();

        Assert.Empty(survivors);
    }

    [Fact]
    public void The_rewrite_keeps_every_line_and_is_pinned()
    {
        var text = new StringBuilder()
            .Append("# Resultful's claim blocks at 6d71010, after the agreed rewrite (ParitySnapshot; do not edit).\n");
        foreach (var (docId, lines) in Rewritten.Value)
        {
            _ = text.Append(docId).Append('\n');
            foreach (var (_, rewritten) in lines)
            {
                _ = text.Append("    ").Append(rewritten.Text).Append('\n');
            }
        }

        Assert.Equal(ClaimLines, Rewritten.Value.Sum(m => m.Lines.Count(l => l.Rewritten.Text.Contains(Arrow, StringComparison.Ordinal))));
        Pinned("resultful.claims", text.ToString());
    }

    [Fact]
    public void Lines_without_a_verdict_are_listed_by_reason()
    {
        var text = new StringBuilder("# Resultful claim lines the agreed rewrite gives no verdict for, by reason (ParitySnapshot; do not edit).\n");
        var unresolved = Rewritten.Value
            .SelectMany(m => m.Lines.SelectMany(l => l.Rewritten.NoVerdicts.Distinct().Select(reason => (reason, m.DocId, l.Raw))))
            .GroupBy(x => x.reason)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (var group in unresolved)
        {
            _ = text.Append('\n').Append("## ").Append(group.Key).Append(" (").Append(group.Count()).Append(")\n");
            foreach (var (_, docId, raw) in group)
            {
                _ = text.Append(docId).Append("\n    ").Append(raw).Append('\n');
            }
        }

        Pinned("resultful.unresolved.txt", text.ToString());
    }

    [Fact]
    public void Each_rule_is_counted()
    {
        var counts = Rewritten.Value.SelectMany(m => m.Lines).SelectMany(l => l.Rewritten.Rules.Distinct())
            .GroupBy(r => r).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Count(),5}  {g.Key}");

        Pinned("resultful.rules.txt", "# Lines each rewrite rule changed (ParitySnapshot; do not edit).\n" + string.Join("\n", counts) + "\n");
    }
}
