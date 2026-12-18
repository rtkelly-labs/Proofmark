using System.Text;
using Proofmark.Expressions;

namespace Proofmark.Hosting;

/// <summary>
/// Builds a fragment's text and its <see cref="SourceMap"/> together: a host writes each run of characters with the
/// document position it came from, so every character of the fragment knows where it was.
/// <code>
/// add.yaml line 4:       Scenario: adds
/// writer.Write("Scenario: adds", at: (4, 5)) ──▶ fragment line 1, and (1, 1) ──▶ add.yaml:4:5
/// </code>
/// </summary>
/// <remarks>
/// A host that unescapes text writes each unescaped run separately, and each escape as its own one-character run at
/// the escape's position: <c>\"</c> at column 9 is <c>Write("\"", at: (3, 9))</c>.
/// </remarks>
/// <param name="path">The path of the document the fragment comes from.</param>
/// <param name="anchor">Where the fragment starts in the document; an empty fragment maps here.</param>
public sealed class FragmentWriter(string path, Position anchor)
{
    private readonly StringBuilder _text = new();
    private readonly List<SourceMap.Segment> _segments = [];
    private int _line = 1;
    private int _column = 1;

    /// <summary>
    /// Appends a run of characters copied from one document line, the first of them at <paramref name="at"/>.
    /// </summary>
    /// <param name="text">The characters; never a line break, which is <see cref="NewLine"/>.</param>
    /// <param name="at">The document position of the first character.</param>
    /// <returns>This writer.</returns>
    /// <exception cref="ArgumentException">The text holds a line break: a host bug, not a document error.</exception>
    public FragmentWriter Write(string text, Position at)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.IndexOf("\n", StringComparison.Ordinal) >= 0 || text.IndexOf("\r", StringComparison.Ordinal) >= 0)
        {
            throw new ArgumentException("A run is one line; write each line break with NewLine().", nameof(text));
        }

        if (text.Length > 0)
        {
            _segments.Add(new SourceMap.Segment(_line, _column, at.Line, at.Column, text.Length));
            _ = _text.Append(text);
            _column += text.Length;
        }

        return this;
    }

    /// <summary>Starts the next fragment line.</summary>
    /// <returns>This writer.</returns>
    public FragmentWriter NewLine()
    {
        _ = _text.Append('\n');
        _line++;
        _column = 1;
        return this;
    }

    /// <summary>Finishes the fragment.</summary>
    /// <param name="kind">What the text is: claims or Gherkin.</param>
    /// <param name="subject">The operation the host found the fragment on, if it knows one (an OpenAPI operationId).</param>
    /// <returns>The fragment, with its text and map.</returns>
    public HostedFragment ToFragment(FragmentKind kind, string? subject = null) =>
        new(kind, subject, _text.ToString(), new SourceMap(path, anchor, [.. _segments]));
}
