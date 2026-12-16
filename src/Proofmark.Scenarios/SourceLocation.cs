namespace Proofmark.Scenarios;

/// <summary>
/// A place in a spec's source: a 1-based line, and a 1-based column counted in UTF-16 code units, as Roslyn counts
/// them, so a generator can report it without mapping.
/// </summary>
/// <remarks><c>  Given x ──▶ (Line 3, Column 3)</c> for the step keyword on the third line.</remarks>
/// <param name="Line">The 1-based line.</param>
/// <param name="Column">The 1-based column, in UTF-16 code units.</param>
public readonly record struct SourceLocation(int Line, int Column)
{
    /// <summary>Formats the location as <c>line:column</c>.</summary>
    /// <returns><c>(3, 5) ──▶ "3:5"</c>.</returns>
    public override string ToString() =>
        Line.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
        Column.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
