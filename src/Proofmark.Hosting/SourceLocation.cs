namespace Proofmark.Hosting;

/// <summary>
/// Where something is in a document: its path and position, as a diagnostic names it.
/// <c>("specs/add.yaml", 3, 5) ──▶ "specs/add.yaml:3:5"</c>.
/// </summary>
/// <param name="Path">The document's path, as its host was given it.</param>
/// <param name="Line">The line, from 1.</param>
/// <param name="Column">The column, from 1.</param>
public sealed record SourceLocation(string Path, int Line, int Column)
{
    /// <summary>Gives the location as <c>path:line:column</c>.</summary>
    /// <returns>The location as text.</returns>
    public override string ToString() => $"{Path}:{Line}:{Column}";
}
