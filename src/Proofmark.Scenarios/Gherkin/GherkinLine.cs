using Proofmark.Expressions;
using Proofmark.Scenarios.Common;

namespace Proofmark.Scenarios.Gherkin;

/// <summary>One source line, with the matching helpers the reader needs.</summary>
internal sealed class GherkinLine
{
    // The whitespace a table cell or tag is trimmed of; a newline written as \n inside a cell is kept.
    private static readonly char[] InlineSpace = [' ', '\t', '\v', '\f', '\r', '\u0085', ' '];

    public GherkinLine(string text, int number, int offset)
    {
        Text = text;
        Number = number;
        Offset = offset;
        var indent = 0;
        while (indent < text.Length && char.IsWhiteSpace(text[indent]))
        {
            indent++;
        }

        Indent = indent;
    }

    /// <summary>The raw line, without its line break.</summary>
    public string Text { get; }

    /// <summary>The 1-based line number.</summary>
    public int Number { get; }

    /// <summary>Where the line starts in the whole text.</summary>
    public int Offset { get; }

    /// <summary>How many whitespace characters start the line.</summary>
    public int Indent { get; }

    public bool IsEmpty => Indent == Text.Length;

    /// <summary>Where the first non-blank character is.</summary>
    public Position Start => At(Indent);

    /// <summary>The line without leading or trailing whitespace.</summary>
    public string Trimmed => Text.Trim();

    public bool StartsWith(string value) => StartsWithAt(Indent, value);

    /// <summary>Whether the line starts with <paramref name="keyword"/> followed by a colon.</summary>
    public bool StartsWithTitleKeyword(string keyword) =>
        StartsWith(keyword) && StartsWithAt(Indent + keyword.Length, ":");

    /// <summary>Where the text after the first <paramref name="length"/> non-blank characters starts, past any gap.</summary>
    public Position TextStart(int length) => At(SkipSpace(Text, Indent + length));

    /// <summary>The text after the first <paramref name="length"/> non-blank characters, trimmed.</summary>
    public string RestTrimmed(int length) => Text.Substring(Indent + length).Trim();

    /// <summary>The location of the character at <paramref name="index"/>; columns count UTF-16 units, as Roslyn does.</summary>
    public Position At(int index) => new(Number, index + 1);

    /// <summary>
    /// Reads a <c># language: xx</c> directive: <c>"  # language : fr "</c> ──▶ <c>fr</c>; any other line ──▶ null.
    /// </summary>
    public string? Language()
    {
        var text = Text;
        var i = SkipSpace(text, 0);
        if (!At(text, i, '#'))
        {
            return null;
        }

        i = SkipSpace(text, i + 1);
        if (!StartsWithAt(text, i, "language"))
        {
            return null;
        }

        i = SkipSpace(text, i + "language".Length);
        if (!At(text, i, ':'))
        {
            return null;
        }

        i = SkipSpace(text, i + 1);
        var start = i;
        while (i < text.Length && IsLanguageChar(text[i]))
        {
            i++;
        }

        return start < i && SkipSpace(text, i) == text.Length ? text.Substring(start, i - start) : null;
    }

    /// <summary>
    /// Splits a tag line into tags, ignoring a trailing comment: <c>"@a @b #note"</c> ──▶ <c>@a</c>, <c>@b</c>. A tag
    /// that holds whitespace gives its index in <paramref name="badTag"/> instead.
    /// </summary>
    public IReadOnlyList<Tag> Tags(out int badTag)
    {
        var text = Text;
        var end = text.Length;
        for (var i = Indent + 1; i < text.Length; i++)
        {
            if (text[i] == '#' && char.IsWhiteSpace(text[i - 1]))
            {
                end = i - 1;
                break;
            }
        }

        List<Tag> tags = [];
        badTag = -1;
        var at = Indent;
        while (at < end)
        {
            var stop = at + 1;
            while (stop < end && text[stop] != '@')
            {
                stop++;
            }

            var name = text.Substring(at, stop - at).TrimEnd();
            if (name.Length > 1)
            {
                if (ContainsWhiteSpace(name))
                {
                    badTag = at;
                    return EquatableList.Of(tags);
                }

                tags.Add(new Tag(At(at), name));
            }

            at = stop;
        }

        return EquatableList.Of(tags);
    }

    /// <summary>
    /// Splits a table row into cells, unescaping <c>\|</c>, <c>\n</c> and <c>\\</c>; text after the last pipe is not a
    /// cell: <c>"| a | b \| c |"</c> ──▶ <c>a</c>, <c>b | c</c>.
    /// </summary>
    public IReadOnlyList<TableCell> Cells()
    {
        var text = Text;
        List<TableCell> cells = [];
        var value = new System.Text.StringBuilder();
        var contentStart = -1;
        var i = Indent + 1;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '|')
            {
                // Stryker disable once Equality : a cell starts after the first pipe, so its content never starts at 0
                cells.Add(new TableCell(At(contentStart < 0 ? i : contentStart), TrimCell(value.ToString())));
                _ = value.Clear();
                contentStart = -1;
                i++;
                continue;
            }

            // Stryker disable once Equality : a cell starts after the first pipe, so its content never starts at 0
            if (contentStart < 0 && Array.IndexOf(InlineSpace, c) < 0)
            {
                contentStart = i;
            }

            if (c == '\\' && i + 1 < text.Length)
            {
                var escaped = text[i + 1];
                if (escaped == 'n')
                {
                    _ = value.Append('\n');
                }
                else
                {
                    if (escaped != '|' && escaped != '\\')
                    {
                        _ = value.Append('\\');
                    }

                    _ = value.Append(escaped);
                }

                i += 2;
                continue;
            }

            _ = value.Append(c);
            i++;
        }

        return EquatableList.Of(cells);
    }

    /// <summary>
    /// Where each character of a cell's unescaped value came from in its raw line, the escapes <see cref="Cells"/>
    /// reads taken back out: for <c>x\|y</c>, the value <c>x|y</c> maps to 0, 1, 3, and its end to 4.
    /// </summary>
    /// <param name="text">The raw line.</param>
    /// <param name="start">Where the cell's value starts in <paramref name="text"/>; a pipe always follows it.</param>
    /// <param name="length">The length of the unescaped value.</param>
    /// <returns>For each index into the value and for its end, the offset from <paramref name="start"/>.</returns>
    public static int[] CellMap(string text, int start, int length)
    {
        var map = new int[length + 1];
        var i = start;
        for (var k = 0; k < length; k++)
        {
            map[k] = i - start;
            if (text[i] == '\\' && text[i + 1] is 'n' or '|' or '\\')
            {
                i++;
            }

            i++;
        }

        map[length] = i - start;
        return map;
    }

    private static bool ContainsWhiteSpace(string value)
    {
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c))
            {
                return true;
            }
        }

        return false;
    }

    private static string TrimCell(string value) => value.Trim(InlineSpace);

    private bool StartsWithAt(int index, string value) => StartsWithAt(Text, index, value);

    private static bool StartsWithAt(string text, int index, string value) =>
        index + value.Length <= text.Length && string.CompareOrdinal(text, index, value, 0, value.Length) == 0;

    private static bool At(string text, int index, char c) => index < text.Length && text[index] == c;

    private static int SkipSpace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        return index;
    }

    private static bool IsLanguageChar(char c) =>
        c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '-' or '_';
}
