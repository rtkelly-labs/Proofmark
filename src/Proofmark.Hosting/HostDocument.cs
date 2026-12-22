namespace Proofmark.Hosting;

/// <summary>
/// A document given to a host: its path and its whole text. Hosts read text, never files, so a source generator can
/// hand them its additional files as they are.
/// </summary>
/// <param name="Path">The document's path; diagnostics name it as given.</param>
/// <param name="Text">The document's text.</param>
public sealed record HostDocument(string Path, string Text)
{
    /// <summary>
    /// Gives one line of the document without its line break: <c>("a\nb", 2) ──▶ "b"</c>, and
    /// <c>("a\nb", 3) ──▶ null</c>.
    /// </summary>
    /// <param name="line">The line, from 1.</param>
    /// <returns>The line's text, or null when the document has no such line.</returns>
    public string? Line(int line)
    {
        if (line < 1)
        {
            return null;
        }

        var start = 0;
        for (var current = 1; current < line; current++)
        {
            var end = Text.IndexOf("\n", start, StringComparison.Ordinal);
            if (end < 0)
            {
                return null;
            }

            start = end + 1;
        }

        var stop = Text.IndexOf("\n", start, StringComparison.Ordinal);
        var text = Text.Substring(start, (stop < 0 ? Text.Length : stop) - start);
        return text.TrimEnd('\r');
    }
}
