using System.Text;
using Proofmark.Expressions;
using Proofmark.Scenarios;
using Xunit;

namespace Proofmark.Generator.Tests.Parity;

/// <summary>
/// Parity, ladder half: Resultful's rewritten claim lines (resultful.claims) counted rung by rung, so progress shows
/// before anything passes. Each member's lines are read as one block, as the generator reads a doc comment, so
/// definitions are parsed and <c>given name</c> resolves; every line the parser refuses is listed with its
/// diagnostics, never dropped. The pinned count is resultful.ladder.txt; <c>PROOFMARK_UPDATE_PARITY=1</c> rewrites it.
/// </summary>
public sealed class ParityLadder
{
    private const string Arrow = " --> ";

    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Parity");

    /// <summary>Each member of resultful.claims and its lines, in file order.</summary>
    internal static List<(string DocId, List<string> Lines)> Members()
    {
        var members = new List<(string, List<string>)>();
        foreach (var line in File.ReadAllLines(Path.Combine(Folder, "resultful.claims")).Where(l => l is not ("" or ['#', ..])))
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

    /// <summary>How each line of the corpus reads: a clean claim, a definition, prose, or refused with diagnostics.</summary>
    internal static List<(string DocId, string Line, string Reading, IReadOnlyList<Diagnostic> Diagnostics)> Readings() =>
    [
        .. Members().SelectMany(member =>
        {
            var block = ClaimParser.ParseBlock(string.Join("\n", member.Lines), new Position(1, 1), TestContext.Current.CancellationToken);
            return member.Lines.Select((text, i) =>
            {
                var diagnostics = block.Diagnostics.Where(d => d.Position.Line == i + 1).ToList();
                var line = block.Lines.FirstOrDefault(l => l.Location.Line == i + 1);
                var reading = diagnostics.Count > 0 ? "refused"
                    : line switch
                    {
                        Claim => "claim",
                        ClaimDefinition => "definition",
                        _ => "prose",
                    };
                return (member.DocId, text, reading, (IReadOnlyList<Diagnostic>)diagnostics);
            });
        }),
    ];

    [Fact]
    public void Every_line_is_counted_and_every_refusal_is_listed()
    {
        var readings = Readings();
        var arrowed = readings.Where(r => r.Line.Contains(Arrow, StringComparison.Ordinal)).ToList();
        var text = new StringBuilder()
            .Append("# Resultful's rewritten claim lines, rung by rung (ParityLadder; do not edit).\n")
            .Append("# A claim line holds the outcome arrow; each member's lines are read as one block.\n\n")
            .Append(Row("claim lines", arrowed.Count))
            .Append(Row("… parsed cleanly as claims", arrowed.Count(r => r.Reading == "claim")))
            .Append(Row("… refused by ClaimParser", arrowed.Count(r => r.Reading == "refused")))
            .Append(Row("… read as prose", arrowed.Count(r => r.Reading == "prose")))
            .Append(Row("definitions", readings.Count(r => r.Reading == "definition")))
            .Append(Row("other lines refused", readings.Count(r => r.Reading == "refused" && !r.Line.Contains(Arrow, StringComparison.Ordinal))));

        foreach (var group in readings.Where(r => r.Reading == "refused")
            .GroupBy(r => string.Join(", ", r.Diagnostics.Select(d => d.Code).Distinct()))
            .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            _ = text.Append('\n').Append("## refused: ").Append(group.Key).Append(" (").Append(group.Count()).Append(")\n");
            foreach (var (docId, line, _, diagnostics) in group)
            {
                _ = text.Append(docId).Append("\n    ").Append(line).Append('\n');
                foreach (var diagnostic in diagnostics)
                {
                    _ = text.Append("    ").Append(diagnostic.Position.Column).Append(": ").Append(diagnostic).Append('\n');
                }
            }
        }

        foreach (var (docId, line, _, _) in arrowed.Where(r => r.Reading == "prose"))
        {
            _ = text.Append('\n').Append("## read as prose\n").Append(docId).Append("\n    ").Append(line).Append('\n');
        }

        Assert.Equal(1169, arrowed.Count);
        ParityFiles.Pinned("resultful.ladder.txt", text.ToString());
    }

    private static string Row(string name, int count) => $"{name,-40}{count,6}\n";
}

/// <summary>The pinned ladder files: compared, or rewritten with <c>PROOFMARK_UPDATE_PARITY=1</c> (or the folder's own variable).</summary>
internal static class ParityFiles
{
    public static void Pinned(string file, string text) => Pinned("Parity", "PROOFMARK_UPDATE_PARITY", file, text);

    /// <summary>A pinned file in <paramref name="folder"/>, rewritten when <paramref name="variable"/> is <c>1</c>.</summary>
    public static void Pinned(string folder, string variable, string file, string text)
    {
        if (Environment.GetEnvironmentVariable(variable) == "1")
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "../../..", folder, file), text);
            return;
        }

        Assert.Equal(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, folder, file)).ReplaceLineEndings("\n"), text);
    }
}
