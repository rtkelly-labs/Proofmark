namespace Proofmark.Hosting;

/// <summary>
/// A line and column in a host's document, both counted from 1: where a run a host writes came from. The host seam's
/// own, so a host takes Proofmark.Hosting with no expression engine behind it.
/// </summary>
/// <param name="Line">The line, counted from 1.</param>
/// <param name="Column">The column, counted from 1.</param>
public readonly record struct DocumentPosition(int Line, int Column)
{
    /// <summary>The position as <c>line:column</c>.</summary>
    /// <returns><c>3:14</c> for line 3, column 14.</returns>
    public override string ToString() => $"{Line}:{Column}";
}
