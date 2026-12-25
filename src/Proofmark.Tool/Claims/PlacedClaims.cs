namespace Proofmark.Tool.Claims;

/// <summary>
/// A block read as <c>.claims</c> text, whose every character knows its place in the file:
/// <code>
/// shop.mjs line 10:   * "tea" -- price() --> 250
/// claims line 2:          "tea" -- price() --> 250
/// (2, 5) ──▶ shop.mjs:10:6
/// </code>
/// </summary>
/// <param name="lines">Its lines, each of one run or more; a run is copied from one line of the file.</param>
internal sealed class PlacedClaims(IReadOnlyList<IReadOnlyList<PlacedText>> lines)
{
    /// <summary>The text.</summary>
    public string Text { get; } = string.Concat(lines.Select(static line => string.Concat(line.Select(static run => run.Text)) + "\n"));

    /// <summary>Where in the file a line and column of <see cref="Text"/> came from; past the last line is on it.</summary>
    public (int Line, int Column) Locate(int line, int column)
    {
        var before = 0;
        var runs = lines[Math.Min(line, lines.Count) - 1];
        foreach (var run in runs.SkipLast(1))
        {
            if (column <= before + run.Text.Length)
            {
                return (run.Line, run.Column + column - before - 1);
            }

            before += run.Text.Length;
        }

        return (runs[^1].Line, runs[^1].Column + column - before - 1);
    }
}
