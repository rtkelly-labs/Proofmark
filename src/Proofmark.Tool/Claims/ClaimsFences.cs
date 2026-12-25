using System.Text.RegularExpressions;

namespace Proofmark.Tool.Claims;

/// <summary>A <c>```claims</c> fence of a Markdown page or a comment: what its info string says, and its text.</summary>
/// <param name="FirstLine">The file's line of the fence's first text line, from 1.</param>
/// <param name="Margin">What each of its lines starts with before its text, such as <c>    /// </c>.</param>
/// <param name="Info">The info string after the backticks, such as <c>claims refuses PM0527</c>.</param>
/// <param name="Text">The lines between the fences, without the margin.</param>
/// <param name="Unclosed">Why the fence never closes, or null for one that does.</param>
internal sealed record ClaimsFence(int FirstLine, string Margin, string Info, string Text, ToolDiagnostic? Unclosed)
{
    /// <summary>The codes a <c>claims refuses PMxxxx...</c> fence expects; none for any other fence.</summary>
    public IReadOnlyList<string> Refuses => Words.Length > 2 && Words[1] == "refuses" ? Words[2..] : [];

    /// <summary>Whether the fence shows claims that don't hold, <c>claims fails</c> or <c>claims refuses PMxxxx</c>.</summary>
    public bool Shown => Words.Length > 1 && Words[1] is "fails" or "refuses";

    private string[] Words => Info.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>
/// The <c>claims</c> fences of a file: those whose info string's first word is <c>claims</c>, as the docs' info strings
/// name their syntax first. In source, what stands before the opening backticks, such as <c>/// </c>, <c> * </c> or a
/// docstring's indent, is the fence's margin, and each of its lines starts with it; so no language needs a reader of its own.
/// </summary>
internal static partial class ClaimsFences
{
    private const string NeverCloses = "PM1010";

    /// <summary>Each claims fence of <paramref name="text"/>, the file at <paramref name="path"/>, in order.</summary>
    public static IReadOnlyList<ClaimsFence> Read(string path, string text)
    {
        var page = path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        var fences = new List<ClaimsFence>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var opening = (page ? PageFence() : SourceFence()).Match(lines[i].TrimEnd());
            if (!opening.Success)
            {
                continue;
            }

            var margin = opening.Groups["margin"].Value;
            var ticks = opening.Groups["ticks"].Value;
            var info = opening.Groups["info"].Value.Trim();
            var claims = info.Split(' ')[0] == "claims";
            var inside = new List<string>();
            var end = i + 1;
            var closed = false;
            while (!closed && end < lines.Length && Inside(lines[end], margin) is { } line)
            {
                closed = line.StartsWith(ticks, StringComparison.Ordinal) && line.Trim('`').Length == 0;
                inside.Add(line);
                end++;
            }

            if (claims)
            {
                fences.Add(new ClaimsFence(i + 2, margin, info, string.Join("\n", closed ? inside[..^1] : inside), closed ? null : Unclosed(path, i + 1, margin, end, lines.Length)));
            }

            // Only a fence that closes hides what is in it: a page can show a claims fence inside a longer one.
            i = closed ? end - 1 : i;
        }

        return fences;
    }

    /// <summary>The line without the fence's margin, or null for a line that does not start with it; a blank line may leave
    /// out the margin's last white space.</summary>
    private static string? Inside(string line, string margin) =>
        line.StartsWith(margin, StringComparison.Ordinal) ? line[margin.Length..].TrimEnd()
        : line.TrimEnd() == margin.TrimEnd() ? ""
        : null;

    private static ToolDiagnostic Unclosed(string path, int opening, string margin, int end, int count) => new(
        path, opening, margin.Length + 1, ToolDiagnostic.Error, NeverCloses,
        $"this claims block never closes, so its claims are not run: {(end == count ? "the file ends first" : $"line {end + 1} does not start as this one does, with '{margin}'")}; close it with three backticks under its first line",
        Bound: false);

    [GeneratedRegex(@"^(?<margin>[\s>*+-]*)(?<ticks>`{3,})(?<info>[^`]*)$")]
    private static partial Regex PageFence();

    // Only a claims fence: elsewhere in source three backticks are often a string's own. A fence on a comment's or a
    // docstring's first line is matched too, so that it is reported and not passed over.
    [GeneratedRegex(@"^(?<margin>(?:[\s/*!#]|[rR]?""""""|''')*)(?<ticks>`{3,})(?<info>\s*claims(?:\s[^`]*)?)$")]
    private static partial Regex SourceFence();
}
