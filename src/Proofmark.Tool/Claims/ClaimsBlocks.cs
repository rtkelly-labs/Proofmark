using System.Text.RegularExpressions;
using Proofmark.Backends.Protocol;

namespace Proofmark.Tool.Claims;

/// <summary>A line of a block: its text, without the comment around it, and where that text starts in the file.</summary>
internal readonly record struct PlacedText(int Line, int Column, string Text);

/// <summary>
/// A block of claims in a comment or a page. However a language's comment holds it, it is read as the text of a
/// <c>.claims</c> file, so there is one grammar:
/// <code>
/// /** @example                      Shop.price
///  * "tea" -- price() --> 250   ──▶     "tea" -- price() --> 250
///  */
/// static price(name) {
/// </code>
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Info">What the opening line says after what opens it: a fence's <c>refuses PM0527</c>.</param>
/// <param name="Opening">Where the block opens.</param>
/// <param name="Lines">Its lines.</param>
/// <param name="Declaration">What its comment documents, and what that is in; null for a page or a comment on nothing.</param>
/// <param name="Unclosed">Why it never closes, or null.</param>
internal sealed partial record ClaimsBlockText(string Path, string Info, PlacedText Opening, IReadOnlyList<PlacedText> Lines, Declaration? Declaration, ToolDiagnostic? Unclosed)
{
    private const string Outcome = "-->";
    private const string UnicodeOutcome = "──▶";

    private const string Tail = "    ";

    private static readonly string[] Unfinished = ["--", Outcome, "──", UnicodeOutcome, "=>", ",", " throws"];

    /// <summary>The codes a <c>claims refuses PMxxxx...</c> fence expects; none for any other block.</summary>
    public IReadOnlyList<string> Refuses => Words.Length > 1 && Words[0] == "refuses" ? Words[1..] : [];

    /// <summary>Whether the block shows claims that don't hold: a <c>claims fails</c> fence.</summary>
    public bool Fails => Words is ["fails"];

    /// <summary>Whether the block names no member of its own: it starts with a claim or a definition.</summary>
    public bool Bare
    {
        get
        {
            var first = Lines.TakeWhile(static line => line.Text.Trim() is not { Length: > 0 } text || text[0] == '#' || text.StartsWith("using ", StringComparison.Ordinal)).Count();
            return first < Lines.Count && (Lines[first].Text[0] == '(' || Enumerable.Range(first, Joined(first) - first + 1).Any(i => HasArrow(Lines[i].Text)));
        }
    }

    private string[] Words => Info.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Whether a line has a claim's outcome arrow.</summary>
    public static bool HasArrow(string line) => (line.Contains($" {Outcome}", StringComparison.Ordinal) || line.StartsWith(Outcome, StringComparison.Ordinal)) || line.Contains(UnicodeOutcome, StringComparison.Ordinal);

    /// <summary>The block as <c>.claims</c> text, under <paramref name="member"/> when it names none, mapped to the file.</summary>
    public PlacedClaims Read(string? member)
    {
        var bare = Bare;
        IReadOnlyList<PlacedText>[] header = bare && member is not null ? [[Opening with { Text = member }]] : [];
        return new PlacedClaims([.. header, .. Claims().Select(claim => bare && Indented(claim[0].Text) ? [claim[0] with { Text = Tail }, .. claim] : claim)]);

        static bool Indented(string text) => text.Length > 0 && !text.StartsWith("using ", StringComparison.Ordinal);
    }

    /// <summary>The block's lines, each claim one of them however many it is written over.</summary>
    private IEnumerable<IReadOnlyList<PlacedText>> Claims()
    {
        for (var first = 0; first < Lines.Count; first++)
        {
            var last = Joined(first);
            yield return [Lines[first], .. Lines.Skip(first + 1).Take(last - first).SelectMany(Continued)];
            first = last;
        }
    }

    /// <summary>A line that goes on with the claim above: the space between them, then its text.</summary>
    private static IEnumerable<PlacedText> Continued(PlacedText line)
    {
        var text = line.Text.TrimStart();
        var at = line with { Column = line.Column + line.Text.Length - text.Length, Text = text };
        return [at with { Text = Note().IsMatch(text) ? Tail : " " }, at];
    }

    /// <summary>
    /// The last line of the claim that starts at line <paramref name="first"/>. A comment is as narrow as its formatter
    /// says, so a claim goes on while a bracket or a string is open, or an arrow, a <c>=></c>, a comma or <c>throws</c> ends the
    /// line, and where an arrow, <c>runs</c> or a note such as <c>(x not called)</c> starts the next. One that never ends stays on its line, to be refused there.
    /// </summary>
    private int Joined(int first)
    {
        var text = Lines[first].Text.Trim();
        if (text.Length == 0 || text[0] == '#')
        {
            return first;
        }

        for (var last = first; ; last++)
        {
            var next = last + 1 < Lines.Count ? Lines[last + 1].Text.Trim() : "";
            if (!Open(text) && !Continues().IsMatch(next))
            {
                return last;
            }

            if (next.Length == 0)
            {
                return first;
            }

            text += " " + next;
        }
    }

    /// <summary>Whether a line stops inside a claim. Only the claim is read: a tail, four spaces after it, is prose, or a
    /// note in brackets.</summary>
    private static bool Open(string text)
    {
        var depth = 0;
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                i += c == '\\' ? 1 : 0;
                quote = c == quote ? '\0' : quote;
            }
            else if (depth == 0 && text.AsSpan(i).StartsWith(Tail, StringComparison.Ordinal))
            {
                return text.AsSpan(i).TrimStart() is ['(', ..] note && !note.Contains(')');
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else
            {
                depth += c is '(' or '[' or '{' ? 1 : c is ')' or ']' or '}' ? -1 : 0;
            }
        }

        return depth > 0 || quote != '\0' || Unfinished.Any(end => text.EndsWith(end, StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^(?:--|──|runs(?:\s{4}|$)|\([^()=]* not called\))")]
    private static partial Regex Continues();

    [GeneratedRegex(@"^\s*\([^()=]* not called\)")]
    private static partial Regex Note();
}

/// <summary>What a comment documents.</summary>
/// <param name="Text">The declaration, to its first bracket.</param>
/// <param name="Around">The declarations it is in, the innermost first.</param>
/// <param name="Package">The file's package or namespace, or an empty text.</param>
internal sealed record Declaration(string Text, IReadOnlyList<string> Around, string Package)
{
    /// <summary>The declaration on to where its brackets close, so its parameters are all in it.</summary>
    public string Whole { get; init; } = Text;
}

/// <summary>Finds the blocks of claims in a page or a source file, as its language's <see cref="CommentStyle"/> says.</summary>
internal static partial class ClaimsBlocks
{
    private const string NeverCloses = "PM1010";

    /// <summary>Each claims block of a Markdown page, in order: a fence whose info string's first word is <c>claims</c>.</summary>
    public static IReadOnlyList<ClaimsBlockText> Page(string path, string text)
    {
        var blocks = new List<ClaimsBlockText>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var opening = PageFence().Match(lines[i].TrimEnd());
            if (!opening.Success)
            {
                continue;
            }

            var margin = opening.Groups["margin"].Value;
            var ticks = opening.Groups["ticks"].Value;
            var info = opening.Groups["info"].Value.Trim();
            var (inside, end) = Delimited(lines, i, margin, line => line.StartsWith(ticks, StringComparison.Ordinal) && line.Trim('`').Length == 0);
            if (info.Split(' ')[0] == "claims")
            {
                blocks.Add(new ClaimsBlockText(path, info["claims".Length..].Trim(), new PlacedText(i + 1, margin.Length + 1, lines[i].Trim()), inside, null, end is null ? Unclosed(path, lines, i, margin, inside) : null));
            }

            // Only a fence that closes hides what is in it: a page can show a claims fence inside a longer one.
            i = end ?? i;
        }

        return blocks;
    }

    /// <summary>Each claims block of a source file, in order.</summary>
    public static IReadOnlyList<ClaimsBlockText> Source(string path, string text, CommentStyle style)
    {
        var blocks = new List<ClaimsBlockText>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            foreach (var form in style.Blocks)
            {
                if ((form.Indent is { } indent ? Indented(path, lines, i, indent) : form.Close is { } close ? Closed(path, lines, i, form.Open!, close) : Tagged(path, lines, i, form.Open!)) is var (block, end))
                {
                    blocks.Add(block with { Declaration = style.Above ? Above(lines, i) : Below(lines, i, end) });
                    i = end;
                    break;
                }
            }
        }

        return blocks;
    }

    /// <summary>A block between two lines of its own. What stands before the opening one, such as <c>/// </c> or
    /// <c> * </c>, is its margin, and each of its lines starts with it.</summary>
    private static (ClaimsBlockText Block, int End)? Closed(string path, string[] lines, int at, string open, string close)
    {
        // A block opened on a comment's or a docstring's first line is matched too, so that it is reported, not passed over.
        var margin = Margin().Match(lines[at]).Value;
        var rest = lines[at][margin.Length..].TrimEnd();
        if (!rest.StartsWith(open, StringComparison.Ordinal) || (rest.Length > open.Length && rest[open.Length] != ' '))
        {
            return null;
        }

        var (inside, end) = Delimited(lines, at, margin, line => line.Trim() == close);
        var block = new ClaimsBlockText(path, rest[open.Length..].Trim(), new PlacedText(at + 1, margin.Length + 1, rest), inside, null, end is null ? Unclosed(path, lines, at, margin, inside) : null);
        return (block, end ?? at);
    }

    /// <summary>What follows a tag such as <c>@example</c>, to the next tag or the comment's end, when it has a claim.</summary>
    private static (ClaimsBlockText Block, int End)? Tagged(string path, string[] lines, int at, string tag)
    {
        var margin = Margin().Match(lines[at]).Value;
        var rest = lines[at][margin.Length..].TrimEnd();
        if (!rest.StartsWith(tag, StringComparison.Ordinal) || (rest.Length > tag.Length && rest[tag.Length] != ' '))
        {
            return null;
        }

        var marker = LineMarker().Match(lines[at]).Groups["marker"].Value;
        if (margin.Trim().Length == 0 && !InComment(lines, at))
        {
            // A decorator, or a string's text.
            return null;
        }

        var inside = new List<PlacedText>();
        var end = at;
        while (end + 1 < lines.Length && Comment(lines, end + 1, marker) is { } line && !line.Text.StartsWith('@'))
        {
            inside.Add(line);
            end++;
        }

        return Holds(inside) ? (new ClaimsBlockText(path, "", new PlacedText(at + 1, margin.Length + 1, rest), Outdented(inside), null, null), end) : null;
    }

    /// <summary>The indented lines of a line comment, which is how Go and RDoc write code, when they have a claim.</summary>
    private static (ClaimsBlockText Block, int End)? Indented(string path, string[] lines, int at, string indent)
    {
        var marker = LineMarker().Match(lines[at]).Groups["marker"].Value;
        var first = marker is "" or "*" ? null : Deep(at);
        if (first is null || first.Value.Text.Length == 0)
        {
            return null;
        }

        var inside = new List<PlacedText>();
        var end = at - 1;
        for (var i = at; i < lines.Length && Deep(i) is { } line; i++)
        {
            inside.Add(line);
            end = line.Text.Length > 0 ? i : end;
        }

        inside = [.. inside.Take(end - at + 1)];
        return Holds(inside) ? (new ClaimsBlockText(path, "", first.Value, Outdented(inside), null, null), end) : null;

        // A blank comment line is in the block; one with less indent ends it.
        PlacedText? Deep(int i)
        {
            var start = lines[i].Length - lines[i].TrimStart().Length + marker.Length;
            return LineMarker().Match(lines[i]).Groups["marker"].Value != marker ? null
                : lines[i].Length == start || lines[i][start..].Trim().Length == 0 ? new PlacedText(i + 1, start + 1, "")
                : lines[i][start..].StartsWith(indent, StringComparison.Ordinal) ? new PlacedText(i + 1, start + indent.Length + 1, lines[i][(start + indent.Length)..].TrimEnd())
                : null;
        }
    }

    /// <summary>The lines after the opening one up to the one that closes it, and that one; null when a line leaves the
    /// margin first, or the file ends.</summary>
    private static (IReadOnlyList<PlacedText> Inside, int? End) Delimited(string[] lines, int at, string margin, Func<string, bool> closes)
    {
        var inside = new List<PlacedText>();
        for (var i = at + 1; i < lines.Length; i++)
        {
            // A blank line may leave out the margin's last white space.
            var line = lines[i].StartsWith(margin, StringComparison.Ordinal) ? lines[i][margin.Length..].TrimEnd()
                : lines[i].TrimEnd() == margin.TrimEnd() ? ""
                : null;
            if (line is null)
            {
                break;
            }

            if (closes(line))
            {
                return (Outdented(inside), i);
            }

            inside.Add(new PlacedText(i + 1, margin.Length + 1, line));
        }

        return (inside, null);
    }

    private static ToolDiagnostic Unclosed(string path, string[] lines, int at, string margin, IReadOnlyList<PlacedText> inside)
    {
        var stop = at + 1 + inside.Count;
        return new ToolDiagnostic(
            path, at + 1, margin.Length + 1, ToolDiagnostic.Error, NeverCloses,
            $"this claims block never closes, so its claims are not run: {(stop == lines.Length ? "the file ends first" : $"line {stop + 1} does not start as this one does, with '{margin}'")}; close it under its first line",
            Bound: false);
    }

    /// <summary>Whether a line that has no marker is in a <c>/*</c> comment.</summary>
    private static bool InComment(string[] lines, int at)
    {
        var edge = lines.Take(at).LastOrDefault(static line => line.Contains("/*", StringComparison.Ordinal) || line.Contains("*/", StringComparison.Ordinal)) ?? "";
        return edge.LastIndexOf("/*", StringComparison.Ordinal) > edge.LastIndexOf("*/", StringComparison.Ordinal);
    }

    /// <summary>A line of the comment <paramref name="marker"/> writes, or null past its end.</summary>
    private static PlacedText? Comment(string[] lines, int at, string marker)
    {
        var match = LineMarker().Match(lines[at]);
        var own = match.Groups["marker"].Value;
        var block = marker is "" or "*";
        if (block ? lines[at].Contains("*/", StringComparison.Ordinal) : own != marker)
        {
            return null;
        }

        var start = match.Groups["marker"].Index + own.Length;
        var text = lines[at][start..].TrimEnd();
        return new PlacedText(at + 1, start + 1 + (text.Length - text.TrimStart().Length), text.TrimStart()) is var placed && text.StartsWith(' ')
            ? new PlacedText(at + 1, start + 2, text[1..])
            : placed;
    }

    /// <summary>Whether lines are claims: one has an outcome arrow, and none opens a fence, which is read by itself.</summary>
    private static bool Holds(List<PlacedText> lines) =>
        lines.Exists(static line => ClaimsBlockText.HasArrow(line.Text)) && !lines.Exists(static line => line.Text.TrimStart().StartsWith("```", StringComparison.Ordinal));

    /// <summary>The lines without the indent all of them have.</summary>
    private static List<PlacedText> Outdented(List<PlacedText> lines)
    {
        var indent = lines.Where(static line => line.Text.Length > 0).Select(static line => line.Text.Length - line.Text.TrimStart().Length).DefaultIfEmpty().Min();
        return [.. lines.Select(line => line.Text.Length == 0 ? line : new PlacedText(line.Line, line.Column + indent, line.Text[indent..]))];
    }

    /// <summary>What a docstring is in: the nearest definition above with less indent.</summary>
    private static Declaration? Above(string[] lines, int at)
    {
        var around = Around(lines, at, static line => DocstringOwner().IsMatch(line));
        return around.Count == 0 ? null : new Declaration(lines[around[0]].Trim(), Texts(lines, around.Skip(1)), "") { Whole = Whole(lines[around[0]].Trim(), lines, around[0] + 1) };
    }

    /// <summary>What stands after a comment: the first line that is no attribute, joined to its first bracket.</summary>
    private static Declaration? Below(string[] lines, int from, int to)
    {
        var marker = LineMarker().Match(lines[from]).Groups["marker"].Value;
        var at = to + 1;
        if (marker is "" or "*")
        {
            at = Array.FindIndex(lines, to, static line => line.Contains("*/", StringComparison.Ordinal)) + 1;
            at = at == 0 ? lines.Length : at;
        }

        while (at < lines.Length && Skipped().IsMatch(lines[at]))
        {
            at++;
        }

        var text = "";
        var first = at;
        while (at < lines.Length && lines[at].Trim().Length > 0 && text.IndexOfAny(['(', '{', ':', '=', ';']) < 0)
        {
            text = $"{text} {lines[at++].Trim()}".Trim();
        }

        return text.Length == 0 ? null : new Declaration(text, Texts(lines, Around(lines, first, static line => Encloses().IsMatch(line))), lines.Select(static line => Package().Match(line)).FirstOrDefault(static match => match.Success)?.Groups["name"].Value.Replace('\\', '.') ?? "") { Whole = Whole(text, lines, at) };
    }

    /// <summary>A declaration with the lines after it to where the brackets it opens close.</summary>
    private static string Whole(string text, string[] lines, int next)
    {
        while (next < lines.Length && text.Count(static c => c == '(') > text.Count(static c => c == ')'))
        {
            text = $"{text} {lines[next++].Trim()}";
        }

        return text;
    }

    private static List<string> Texts(string[] lines, IEnumerable<int> at) => [.. at.Select(i => lines[i].Trim())];

    /// <summary>Where the lines above are, each with less indent than the one under it, that <paramref name="matters"/> keeps.</summary>
    private static List<int> Around(string[] lines, int at, Func<string, bool> matters)
    {
        var found = new List<int>();
        var indent = Indent(lines[at]);
        for (var i = at - 1; i >= 0 && indent > 0; i--)
        {
            if (lines[i].Trim().Length > 0 && Indent(lines[i]) < indent && matters(lines[i]))
            {
                indent = Indent(lines[i]);
                found.Add(i);
            }
        }

        return found;

        static int Indent(string line) => line.Length - line.TrimStart().Length;
    }

    [GeneratedRegex(@"^(?<margin>[\s>*+-]*)(?<ticks>`{3,})(?<info>[^`]*)$")]
    private static partial Regex PageFence();

    [GeneratedRegex(@"^(?:[\s/*!#]|[rR]?""""""|''')*")]
    private static partial Regex Margin();

    [GeneratedRegex(@"^\s*(?<marker>/{2,3}!?|#|\*(?!/)|)")]
    private static partial Regex LineMarker();

    [GeneratedRegex(@"^\s*(?:@|#|//|\[|template\b)")]
    private static partial Regex Skipped();

    [GeneratedRegex(@"\b(?:class|interface|trait|struct|enum|record|module|namespace|impl|object)\b|=\s*(?:Struct|Class|Data)\b")]
    private static partial Regex Encloses();

    [GeneratedRegex(@"^\s*(?:async\s+)?(?:def|class)\s")]
    private static partial Regex DocstringOwner();

    [GeneratedRegex(@"^(?:package|namespace)\s+(?<name>[\w.\\]+)\s*;?\s*$")]
    private static partial Regex Package();
}
