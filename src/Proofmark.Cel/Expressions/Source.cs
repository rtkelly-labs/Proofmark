namespace Proofmark.Expressions;

/// <summary>
/// The text of one expression, and where it sits in the document that holds it. An expression embedded in a
/// Gherkin step or a doc-comment line gives its host line and column as the origin, so every diagnostic points at
/// the host document rather than at the expression alone.
/// </summary>
/// <example>
/// <code>
/// new Source("1 +", line: 7, column: 11).Locate(3) ──▶ 7:14
/// </code>
/// </example>
public sealed class Source
{
    /// <summary>A source that starts at line 1, column 1.</summary>
    /// <param name="text">The expression text.</param>
    public Source(string text)
        : this(text, 1, 1)
    {
    }

    /// <summary>A source whose first character is at the given host line and column (both counted from 1).</summary>
    /// <param name="text">The expression text.</param>
    /// <param name="line">The host line of the first character.</param>
    /// <param name="column">The host column of the first character.</param>
    public Source(string text, int line, int column)
    {
        Text = text ?? string.Empty;
        _lineStarts = LineStarts(Text);
        // Stryker disable once Equality : a line of 1 stays 1 either way
        Line = line < 1 ? 1 : line;
        // Stryker disable once Equality : a column of 1 stays 1 either way
        Column = column < 1 ? 1 : column;
    }

    private static readonly int[] OneLine = [0];

    private readonly int[] _lineStarts;

    /// <summary>The expression text.</summary>
    public string Text { get; }

    /// <summary>The host line of the first character, counted from 1.</summary>
    public int Line { get; }

    /// <summary>The host column of the first character, counted from 1.</summary>
    public int Column { get; }

    /// <summary>The host line and column of an offset into <see cref="Text"/>; an offset past the end is the end.</summary>
    /// <param name="offset">The offset into the text.</param>
    /// <returns>The host position.</returns>
    public Position Locate(int offset)
    {
        var end = Math.Max(0, Math.Min(offset, Text.Length));

        // The last line start at or before the offset; an offset just past a line break starts the next line.
        var index = Array.BinarySearch(_lineStarts, end);
        index = index < 0 ? ~index - 1 : index;
        return index == 0 ? new Position(Line, Column + end) : new Position(Line + index, 1 + end - _lineStarts[index]);
    }

    /// <summary>
    /// Where each line of the text starts, made when a position is first asked for, so a long Gherkin file with an
    /// error on every line locates each in a binary search rather than a scan from the start. Text on one line, the
    /// usual expression, shares one table.
    /// </summary>
    private static int[] LineStarts(string text)
    {
        var breaks = 0;
        foreach (var c in text)
        {
            breaks += c == '\n' ? 1 : 0;
        }

        if (breaks == 0)
        {
            return OneLine;
        }

        var starts = new int[breaks + 1];
        for (int i = 0, line = 1; line <= breaks; i++)
        {
            if (text[i] == '\n')
            {
                starts[line++] = i + 1;
            }
        }

        return starts;
    }

    /// <summary>A bounded window of the line of <see cref="Text"/> that holds an offset, and the caret's column in it.</summary>
    internal (string Line, int Column) Window(int offset, int limit)
    {
        var at = Math.Max(0, Math.Min(offset, Text.Length));
        var start = at == 0 ? 0 : Text.LastIndexOf("\n", at - 1, StringComparison.Ordinal) + 1;
        var end = Text.IndexOf("\n", at, StringComparison.Ordinal);
        end = end < 0 ? Text.Length : end;
        while (end > start && Text[end - 1] == '\r')
        {
            end--;
        }

        var length = end - start;
        var column = at - start;
        if (length <= limit)
        {
            return (Text.Substring(start, length), column);
        }

        var from = Math.Max(0, Math.Min(column - (limit / 2), length - limit));
        return (Text.Substring(start + from, limit), column - from);
    }
}

/// <summary>A line and column in a host document, both counted from 1.</summary>
/// <param name="Line">The line, counted from 1.</param>
/// <param name="Column">The column, counted from 1.</param>
public readonly record struct Position(int Line, int Column)
{
    /// <summary>The position as <c>line:column</c>.</summary>
    /// <returns><c>3:14</c> for line 3, column 14.</returns>
    public override string ToString() => $"{Line}:{Column}";
}

/// <summary>A range of characters in a <see cref="Source"/>: from <see cref="Start"/> up to, not including, <see cref="End"/>.</summary>
/// <param name="Start">The offset of the first character.</param>
/// <param name="End">The offset just past the last character.</param>
public readonly record struct Span(int Start, int End)
{
    /// <summary>The number of characters covered.</summary>
    public int Length => End - Start;

    /// <summary>The span from the start of one span to the end of another.</summary>
    /// <param name="first">The span that starts the range.</param>
    /// <param name="last">The span that ends the range.</param>
    /// <returns>The covering span.</returns>
    public static Span Cover(Span first, Span last) => new(first.Start, last.End);
}
