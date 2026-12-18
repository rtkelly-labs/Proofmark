namespace Proofmark.Generator.Model;

/// <summary>
/// A place in a source file, 1-based, as a <c>#line</c> directive and a diagnostic both need it. Generated tests map
/// back to it, so a failure's stack trace and a build error point at the doc line, the <c>.feature</c> step or the
/// Examples row.
/// <code>
/// SourceSpot("Option.cs", 21, 13) ── ToString() ──▶ "Option.cs(21,13)"
/// </code>
/// </summary>
/// <param name="Path">The file, as the compiler names it.</param>
/// <param name="Line">The 1-based line.</param>
/// <param name="Column">The 1-based column.</param>
internal sealed record SourceSpot(string Path, int Line, int Column)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Path}({Line},{Column})";

    /// <summary>The line and column as a message names them: <c>68:6</c>.</summary>
    public string Place => $"{Line}:{Column}";
}
