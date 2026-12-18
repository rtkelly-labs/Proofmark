using Proofmark.Expressions;
using Proofmark.Scenarios;

namespace Proofmark.Tool.Claims;

/// <summary>
/// The canonical layout of a <c>.claims</c> file. It moves and respaces, and never changes what a line says:
/// <list type="bullet">
/// <item>a claim is printed by <see cref="ClaimPrinter"/>, which keeps every piece as written: one space around each
/// arrow, <c>, </c> between inputs, four spaces before each note, and the ASCII arrows;</item>
/// <item>a definition reads <c>(name = value)</c>; the using lines above the first header are sorted, once each;</item>
/// <item>a claim, a definition and an indented comment are indented four spaces; trailing white space goes;</item>
/// <item>a definition comes before the claims of its section (the lines under a margin comment, or the block), with the
/// indented comments directly above it: a definition stands for the whole block wherever it is written;</item>
/// <item>one blank line separates blocks, none sits under a header or starts or ends the file, and runs of blank lines
/// are one.</item>
/// </list>
/// A line the parser refuses, or one the printer can't print as itself, keeps its text: only its indent and its
/// trailing white space change. The file's line ending is kept.
/// </summary>
internal static class ClaimsFormatter
{
    private const string Indent = "    ";

    /// <summary><paramref name="text"/> in canonical layout.</summary>
    public static string Format(string text) => Format(text, PrintLine);

    /// <summary><paramref name="text"/> in canonical layout, each claim printed by <paramref name="print"/>, which gives an
    /// empty string for a claim it can't print as itself.</summary>
    public static string Format(string text, Func<Claim, string> print)
    {
        var file = ClaimsText.Read(text);
        List<Line> lines =
        [
            .. Preamble(file.Preamble, print),
            .. file.Blocks.SelectMany(block => Hoisted(block.Lines).Select(line => Render(line, print)).Prepend(new Line(block.Header.Text, ClaimsLineKind.Header))),
        ];
        return string.Concat(Spaced(lines).Select(line => line + file.Newline));
    }

    /// <summary>A rendered line and what it was.</summary>
    private sealed record Line(string Text, ClaimsLineKind Kind, bool Indented = false);

    /// <summary>The lines above the first header, each run of adjacent using lines sorted, a namespace imported twice
    /// imported once.</summary>
    private static IEnumerable<Line> Preamble(IReadOnlyList<ClaimsLine> preamble, Func<Claim, string> print)
    {
        var run = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var line in preamble.Append(null))
        {
            if (line is { Kind: ClaimsLineKind.Using })
            {
                _ = run.Add($"using {line.Text["using ".Length..].Trim()}");
                continue;
            }

            foreach (var import in run)
            {
                yield return new Line(import, ClaimsLineKind.Using);
            }

            run.Clear();
            if (line is not null)
            {
                yield return Render(line, print);
            }
        }
    }

    /// <summary>A block's lines, each section's definitions first. A comment at the margin starts a section, naming the
    /// claims under it, so a definition never moves past one.</summary>
    private static IEnumerable<ClaimsLine> Hoisted(IReadOnlyList<ClaimsLine> lines)
    {
        var section = new List<ClaimsLine>();
        foreach (var line in lines.Append(null))
        {
            if (line is null or { Kind: ClaimsLineKind.Comment, Indented: false })
            {
                foreach (var hoisted in HoistedSection(section))
                {
                    yield return hoisted;
                }

                section = [];
            }

            if (line is not null)
            {
                section.Add(line);
            }
        }
    }

    /// <summary>A section's lines with its definitions, each with the indented comments directly above it, moved before
    /// its first claim (and the comments directly above that), in order. A definition stands for the whole block wherever
    /// it is written, and the definitions keep their order, so the first of two with one name is still first.</summary>
    private static List<ClaimsLine> HoistedSection(List<ClaimsLine> lines)
    {
        var moving = new bool[lines.Count];
        for (var end = 0; end < lines.Count; end++)
        {
            if (!IsDefinition(lines[end]))
            {
                continue;
            }

            moving[end] = true;
            for (var i = end - 1; i >= 0 && IsIndentedComment(lines[i]); i--)
            {
                moving[i] = true;
            }
        }

        // The definitions go before the first body line and the comments directly above it. Nothing above that moves:
        // each definition is a body line, so the comments it takes start at or after it.
        var at = 0;
        while (at < lines.Count && lines[at].Kind != ClaimsLineKind.Body)
        {
            at++;
        }

        while (at > 0 && IsIndentedComment(lines[at - 1]))
        {
            at--;
        }

        return [.. lines.Take(at), .. lines.Where((_, i) => i >= at && moving[i]), .. lines.Where((_, i) => i >= at && !moving[i])];
    }

    private static bool IsIndentedComment(ClaimsLine line) => line is { Kind: ClaimsLineKind.Comment, Indented: true };

    /// <summary>Whether a body line parses as a definition with no diagnostic.</summary>
    private static bool IsDefinition(ClaimsLine line) =>
        line.Kind == ClaimsLineKind.Body && ClaimParser.ParseLine(line.Text, new Position(1, 1)) is { Line: ClaimDefinition, Diagnostics.Count: 0 };

    /// <summary>The claim as <see cref="ClaimPrinter.TryPrintLine"/> prints it: empty when it doesn't fit on one line as
    /// itself (which, for a claim read from one line, it always does).</summary>
    private static string PrintLine(Claim claim)
    {
        _ = ClaimPrinter.TryPrintLine(claim, out var line);
        return line;
    }

    private static Line Render(ClaimsLine line, Func<Claim, string> print) => line.Kind switch
    {
        ClaimsLineKind.Blank => new Line("", ClaimsLineKind.Blank),
        ClaimsLineKind.Comment => new Line(line.Indented ? Indent + line.Text : line.Text, ClaimsLineKind.Comment, line.Indented),
        ClaimsLineKind.Body => new Line(Indent + Canonical(line.Text, print), ClaimsLineKind.Body, Indented: true),
        _ => new Line(line.Text, line.Kind),
    };

    /// <summary>A claim or definition as printed, or the text as it is when it doesn't parse cleanly or print as itself.</summary>
    private static string Canonical(string text, Func<Claim, string> print)
    {
        var parsed = ClaimParser.ParseLine(text, new Position(1, 1));
        return parsed.Diagnostics.Count > 0 ? text : parsed.Line switch
        {
            Claim claim => print(claim) switch { "" => text, var printed => printed },
            ClaimDefinition definition => $"({definition.Name.Text} = {definition.Value.Text})",
            _ => text,
        };
    }

    /// <summary>The lines with one blank line before each header (and the margin comments directly above it), none
    /// directly under one or at either end, and no two blank lines together.</summary>
    private static IEnumerable<string> Spaced(List<Line> lines)
    {
        var spaced = new List<Line>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Kind == ClaimsLineKind.Blank && (spaced.Count == 0 || spaced[^1].Kind is ClaimsLineKind.Blank or ClaimsLineKind.Header))
            {
                continue;
            }

            if (spaced.Count > 0 && spaced[^1].Kind != ClaimsLineKind.Blank && StartsHeaderGroup(lines, i))
            {
                spaced.Add(new Line("", ClaimsLineKind.Blank));
            }

            spaced.Add(line);
        }

        while (spaced.Count > 0 && spaced[^1].Kind == ClaimsLineKind.Blank)
        {
            spaced.RemoveAt(spaced.Count - 1);
        }

        return spaced.Select(static line => line.Text);
    }

    /// <summary>Whether line <paramref name="i"/> is a header, or the first of the margin comments directly above one.</summary>
    private static bool StartsHeaderGroup(List<Line> lines, int i)
    {
        if (i > 0 && IsMarginComment(lines[i - 1]))
        {
            return false;
        }

        var j = i;
        while (j < lines.Count && IsMarginComment(lines[j]))
        {
            j++;
        }

        return j < lines.Count && lines[j].Kind == ClaimsLineKind.Header;
    }

    private static bool IsMarginComment(Line line) => line.Kind == ClaimsLineKind.Comment && !line.Indented;
}
