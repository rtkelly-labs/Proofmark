namespace Proofmark.Hosting;

/// <summary>
/// A position in a text, counted from 1: <c>(Line: 3, Column: 5)</c> is the fifth character of the third line.
/// </summary>
/// <param name="Line">The line, from 1.</param>
/// <param name="Column">The column, from 1.</param>
public readonly record struct SourcePosition(int Line, int Column)
{
    /// <summary>Gives the position as <c>line:column</c>: <c>(3, 5) ──▶ "3:5"</c>.</summary>
    /// <returns>The position as text.</returns>
    public override string ToString() => $"{Line}:{Column}";
}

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
