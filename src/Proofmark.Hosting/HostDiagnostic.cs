using System.Text;

namespace Proofmark.Hosting;

/// <summary>
/// Something wrong in a document, at its own file, line and column: a host's reading errors, and the catalogue's.
/// Errors are values; a host never throws for a bad document.
/// <code>
/// ("PM0901", "no host reads 'notes.txt'; the hosts are yaml-claims", notes.txt:1:1)
/// ──▶ error PM0901 at notes.txt:1:1
///     first line of notes.txt
///     ^ no host reads 'notes.txt'; the hosts are yaml-claims
/// </code>
/// </summary>
/// <param name="Code">A stable code: <c>PM09xx</c> for the catalogue's, a host's own prefix for its.</param>
/// <param name="Message">One sentence in Proofmark's words, then an optional hint after a semicolon.</param>
/// <param name="Location">Where in the document it is.</param>
public sealed record HostDiagnostic(string Code, string Message, SourceLocation Location)
{
    /// <summary>
    /// Renders the diagnostic as the reader sees it: a header, the document's line, and a caret under the column.
    /// When <paramref name="document"/> isn't the diagnostic's document or has no such line, the line and caret are
    /// left out and the message follows the header.
    /// </summary>
    /// <param name="document">The document the diagnostic is in.</param>
    /// <returns>The rendered text, lines joined by <c>\n</c>.</returns>
    public string Render(HostDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var header = $"error {Code} at {Location}";
        var line = string.Equals(document.Path, Location.Path, StringComparison.Ordinal) ? document.Line(Location.Line) : null;
        if (line is null)
        {
            return $"{header}\n{Message}";
        }

        // The caret's padding copies the line's tabs, so it sits under the column however tabs are shown.
        var pad = new StringBuilder();
        for (var i = 0; i < Location.Column - 1; i++)
        {
            _ = pad.Append(i < line.Length && line[i] == '\t' ? '\t' : ' ');
        }

        return $"{header}\n{line}\n{pad}^ {Message}";
    }
}
