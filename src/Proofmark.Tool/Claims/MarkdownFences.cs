namespace Proofmark.Tool.Claims;

/// <summary>A <c>```claims</c> fence of a Markdown page: what its info string says, and its text.</summary>
/// <param name="FirstLine">The page line of the fence's first text line, from 1.</param>
/// <param name="Info">The info string after the backticks, such as <c>claims refuses PM0527</c>.</param>
/// <param name="Text">The lines between the fences.</param>
internal sealed record ClaimsFence(int FirstLine, string Info, string Text)
{
    /// <summary>The codes a <c>claims refuses PMxxxx...</c> fence expects; none for any other fence.</summary>
    public IReadOnlyList<string> Refuses
    {
        get
        {
            var words = Info.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return words.Length > 2 && words[1] == "refuses" ? words[2..] : [];
        }
    }
}

/// <summary>The <c>claims</c> fences of a Markdown page: a fence whose info string's first word is <c>claims</c>, as the
/// docs' info strings name their syntax first.</summary>
internal static class MarkdownFences
{
    /// <summary>Each claims fence of <paramref name="page"/>, in order; a fence left open runs to the page's end.</summary>
    public static IReadOnlyList<ClaimsFence> Claims(string page)
    {
        var fences = new List<ClaimsFence>();
        var lines = page.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var opening = lines[i].TrimEnd('\r');
            if (!opening.StartsWith("```", StringComparison.Ordinal))
            {
                continue;
            }

            var info = opening.TrimStart('`').Trim();
            var start = i + 1;
            var end = start;
            while (end < lines.Length && !lines[end].TrimEnd('\r').StartsWith("```", StringComparison.Ordinal))
            {
                end++;
            }

            if (info.Split(' ')[0] == "claims")
            {
                fences.Add(new ClaimsFence(start + 1, info, string.Join("\n", lines[start..end].Select(static line => line.TrimEnd('\r')))));
            }

            i = end;
        }

        return fences;
    }
}
