namespace Proofmark.Tool.Claims;

/// <summary>What a line of a <c>.claims</c> file is, by its first character, as the generator's reader sorts them.</summary>
internal enum ClaimsLineKind
{
    /// <summary>Empty or white space only.</summary>
    Blank,

    /// <summary>A <c>#</c> comment, at the margin or indented.</summary>
    Comment,

    /// <summary>A <c>using Namespace</c> line at the margin.</summary>
    Using,

    /// <summary>Any other line at the margin: a member's header.</summary>
    Header,

    /// <summary>An indented line that is no comment: a claim, a definition, or prose the file can't hold.</summary>
    Body,
}

/// <summary>One line of a <c>.claims</c> file.</summary>
/// <param name="Number">Its line number, from 1.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Text">Its text without the white space around it.</param>
/// <param name="Column">The column its text starts at, from 1.</param>
internal sealed record ClaimsLine(int Number, ClaimsLineKind Kind, string Text, int Column)
{
    /// <summary>Whether the line starts with white space.</summary>
    public bool Indented => Column > 1;
}

/// <summary>A member's header and the body lines under it, up to the next header.</summary>
/// <param name="Header">The header line.</param>
/// <param name="Lines">Every line after the header up to the next one, blank lines and comments included.</param>
internal sealed record ClaimsBlock(ClaimsLine Header, IReadOnlyList<ClaimsLine> Lines)
{
    /// <summary>The block's claims and definitions, in order.</summary>
    public IEnumerable<ClaimsLine> Body => Lines.Where(static line => line.Kind == ClaimsLineKind.Body);
}

/// <summary>
/// A <c>.claims</c> file, split into lines and blocks the way <c>Proofmark.Generator</c>'s <c>ClaimsFile</c> reads it: a
/// line at the margin is a header or a <c>using</c> line, an indented one belongs to the header above it, a blank line or a
/// <c>#</c> comment is skipped. It never throws for any text.
/// </summary>
internal sealed class ClaimsText
{
    private ClaimsText(IReadOnlyList<ClaimsLine> lines, string newline)
    {
        Lines = lines;
        Newline = newline;
        var blocks = new List<ClaimsBlock>();
        var before = new List<ClaimsLine>();
        (ClaimsLine Header, List<ClaimsLine> Lines)? open = null;
        foreach (var line in lines)
        {
            if (line.Kind == ClaimsLineKind.Header)
            {
                if (open is { } done)
                {
                    blocks.Add(new ClaimsBlock(done.Header, done.Lines));
                }

                open = (line, []);
            }
            else if (open is { } current)
            {
                current.Lines.Add(line);
            }
            else
            {
                before.Add(line);
            }
        }

        if (open is { } last)
        {
            blocks.Add(new ClaimsBlock(last.Header, last.Lines));
        }

        Blocks = blocks;
        Preamble = before;
    }

    /// <summary>Every line, in order.</summary>
    public IReadOnlyList<ClaimsLine> Lines { get; }

    /// <summary>The lines above the first header: comments, <c>using</c> lines, and any indented line under no member.</summary>
    public IReadOnlyList<ClaimsLine> Preamble { get; }

    /// <summary>Each header with the lines under it.</summary>
    public IReadOnlyList<ClaimsBlock> Blocks { get; }

    /// <summary>The file's line ending: <c>\r\n</c> when its first line ends so, else <c>\n</c>.</summary>
    public string Newline { get; }

    /// <summary>Reads <paramref name="text"/>.</summary>
    public static ClaimsText Read(string text)
    {
        var raw = text.Split('\n');
        var newline = raw.Length > 1 && raw[0].EndsWith('\r') ? "\r\n" : "\n";
        var count = raw[^1].Length == 0 ? raw.Length - 1 : raw.Length;
        var lines = new List<ClaimsLine>(count);
        for (var i = 0; i < count; i++)
        {
            lines.Add(Classify(i + 1, raw[i].TrimEnd('\r')));
        }

        return new ClaimsText(lines, newline);
    }

    private static ClaimsLine Classify(int number, string line)
    {
        var text = line.Trim();
        var column = line.Length - line.TrimStart().Length + 1;
        if (text.Length == 0)
        {
            return new ClaimsLine(number, ClaimsLineKind.Blank, text, 1);
        }

        if (text[0] == '#')
        {
            return new ClaimsLine(number, ClaimsLineKind.Comment, text, column);
        }

        if (column > 1)
        {
            return new ClaimsLine(number, ClaimsLineKind.Body, text, column);
        }

        return new ClaimsLine(number, text.StartsWith("using ", StringComparison.Ordinal) ? ClaimsLineKind.Using : ClaimsLineKind.Header, text, column);
    }
}
