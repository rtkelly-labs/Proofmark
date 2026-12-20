using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Proofmark.Tool.Explaining;

/// <summary>A code's entry in the error catalogue: its section, what the section says first, its rows and its pages.</summary>
/// <param name="Code">The code, such as <c>PM0521</c>.</param>
/// <param name="Section">The section's title, such as <c>Claims bound to their members (PM0520–PM0534)</c>.</param>
/// <param name="LeadIn">The section's text before its table, which says what its examples assume.</param>
/// <param name="Rows">Each row of the code: an example, and the message it gives.</param>
/// <param name="Pages">The pages that own the code's range, as <c>Names (docs/05-names.md)</c>.</param>
internal sealed record CatalogueEntry(string Code, string Section, string LeadIn, IReadOnlyList<(string Example, string Message)> Rows, IReadOnlyList<string> Pages);

/// <summary>
/// The error catalogue, docs/12-errors.md, embedded in the tool and read as its tables: each <c>## </c> section's rows
/// (<c>| Code | Example | Message |</c>), and the range table that names the pages owning each code. The page is the one
/// source; the tool keeps no copy of its words.
/// </summary>
internal static partial class Catalogue
{
    private static readonly IReadOnlyDictionary<string, CatalogueEntry> Entries = Read(Embedded());

    /// <summary>Every code the catalogue lists, in order.</summary>
    public static IEnumerable<string> Codes => Entries.Keys.Order(StringComparer.Ordinal);

    /// <summary>The entry for <paramref name="code"/> (any case), or null when the catalogue has none.</summary>
    public static CatalogueEntry? Find(string code) => Entries.GetValueOrDefault(code.ToUpperInvariant());

    /// <summary>The entries of a catalogue page's text, by code.</summary>
    internal static IReadOnlyDictionary<string, CatalogueEntry> Read(string page)
    {
        var lines = page.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var ranges = new List<(int Low, int High, IReadOnlyList<string> Pages)>();
        var rows = new List<(string Code, string Section, string LeadIn, string Example, string Message)>();
        var (section, leadIn, inRanges) = ("", new List<string>(), false);
        foreach (var line in lines)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                (section, leadIn, inRanges) = (line[3..].Trim(), [], false);
            }
            else if (line.StartsWith("| Range |", StringComparison.Ordinal))
            {
                inRanges = true;
            }
            else if (line.StartsWith("| PM", StringComparison.Ordinal) && Cells(line) is [var first, var second, var third, ..])
            {
                if (inRanges)
                {
                    var (low, high) = Range(first);
                    ranges.Add((low, high, [.. Link().Matches(third).Select(static link => $"{link.Groups[1].Value} (docs/{link.Groups[2].Value})")]));
                }
                else
                {
                    rows.Add((first, section, string.Join(" ", leadIn), Plain(second), Plain(third)));
                }
            }
            else if (!line.StartsWith('|') && section.Length > 0 && rows.All(row => row.Section != section))
            {
                leadIn = line.Trim().Length > 0 ? [.. leadIn, line.Trim()] : leadIn;
            }
        }

        return rows.GroupBy(static row => row.Code, StringComparer.Ordinal).ToDictionary(
            static group => group.Key,
            group => new CatalogueEntry(
                group.Key,
                group.First().Section,
                Plain(group.First().LeadIn),
                [.. group.Select(static row => (row.Example, row.Message))],
                ranges.Where(range => Number(group.Key) is var number && number >= range.Low && number <= range.High).SelectMany(static range => range.Pages).ToList()),
            StringComparer.Ordinal);
    }

    private static string Embedded()
    {
        using var stream = typeof(Catalogue).Assembly.GetManifestResourceStream("errors.md")!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>A table row's cells, split at the pipes outside code spans, each trimmed, an escaped pipe made plain.</summary>
    private static List<string> Cells(string line)
    {
        var (cells, cell, code) = (new List<string>(), new StringBuilder(), false);
        for (var at = 1; at < line.Length; at++)
        {
            if (line[at] == '|' && !code && line[at - 1] != '\\')
            {
                cells.Add(cell.ToString().Trim().Replace("\\|", "|", StringComparison.Ordinal));
                _ = cell.Clear();
                continue;
            }

            code ^= line[at] == '`';
            _ = cell.Append(line[at]);
        }

        return cells;
    }

    /// <summary>A range's codes as numbers: <c>PM01xx–PM04xx</c> is 100 to 499, <c>PM08xx</c> 800 to 899.</summary>
    private static (int Low, int High) Range(string range)
    {
        var ends = range.Split('–');
        return (Number(ends[0].Replace("xx", "00", StringComparison.Ordinal)), Number(ends[^1].Replace("xx", "99", StringComparison.Ordinal)));
    }

    private static int Number(string code) => int.Parse(code.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>Markdown made terminal text: code spans and links as their text.</summary>
    private static string Plain(string text) => Link().Replace(text, "$1").Replace("`", "", StringComparison.Ordinal);

    [GeneratedRegex(@"\[([^\]]+)\]\(\./([^)]+)\)")]
    private static partial Regex Link();
}
