using Proofmark.Expressions;

namespace Proofmark.Hosting;

/// <summary>
/// Maps a position in a fragment to the position in its document that the character came from, so a diagnostic
/// on a fragment points at the original file. Built by a <see cref="FragmentWriter"/>, never by hand, so the map
/// and the fragment's text can't disagree.
/// <code>
/// add.yaml line 3:   - "1 ── add(1, 2) ──▶ 3"
/// fragment line 1:   1 ── add(1, 2) ──▶ 3
/// (1, 6) ──▶ add.yaml:3:11
/// </code>
/// </summary>
/// <remarks>
/// A column past the end of a fragment line continues from that line's last character, so a caret at the end of an
/// expression lands just after it in the document. A blank fragment line, or a line past the fragment's end, maps to
/// just after the last character written before it, or to the fragment's anchor when nothing was.
/// </remarks>
public sealed class SourceMap : IEquatable<SourceMap>
{
    private readonly Segment[] _segments;

    internal SourceMap(string path, Position anchor, Segment[] segments)
    {
        Path = path;
        Anchor = anchor;
        _segments = segments;
    }

    /// <summary>The path of the document the fragment came from.</summary>
    public string Path { get; }

    /// <summary>Where the fragment starts in its document: what a fragment with no text maps to.</summary>
    public Position Anchor { get; }

    /// <summary>
    /// Maps a fragment position to its document location. Positions below 1 count as 1, so any position maps.
    /// </summary>
    /// <param name="line">The fragment line, from 1.</param>
    /// <param name="column">The fragment column, from 1.</param>
    /// <returns>The document location the character came from.</returns>
    public SourceLocation Locate(int line, int column)
    {
        line = Math.Max(line, 1);
        column = Math.Max(column, 1);

        // Segments are in fragment order. The last one on the line that starts at or before the column holds it; a
        // written line always starts with a segment at column 1, so a written line always has one.
        Segment? holder = null;
        Segment? before = null;
        foreach (var segment in _segments)
        {
            if (segment.FragmentLine < line)
            {
                before = segment;
            }
            else if (segment.FragmentLine == line && segment.FragmentColumn <= column)
            {
                holder = segment;
            }
        }

        if (holder is { } h)
        {
            return new SourceLocation(Path, h.DocumentLine, h.DocumentColumn + (column - h.FragmentColumn));
        }

        return before is { } b
            ? new SourceLocation(Path, b.DocumentLine, b.DocumentColumn + b.Length)
            : new SourceLocation(Path, Anchor.Line, Anchor.Column);
    }

    /// <summary>
    /// Two maps are equal when they were written alike: the same path, anchor and runs. The same text cut into
    /// different runs maps alike but compares unequal, which only costs a source generator a cache miss.
    /// </summary>
    /// <param name="other">The other map.</param>
    /// <returns>Whether the maps are equal.</returns>
    public bool Equals(SourceMap? other) =>
        other is not null
        && string.Equals(Path, other.Path, StringComparison.Ordinal)
        && Anchor == other.Anchor
        && _segments.SequenceEqual(other._segments);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SourceMap);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        // netstandard2.0 has no HashCode type. Any combination keeps the contract (equal maps, equal hashes), so a
        // mutant of the arithmetic is equivalent.
        // Stryker disable once Arithmetic : equal maps still hash equally; GetHashCode promises nothing more.
        var hash = (StringComparer.Ordinal.GetHashCode(Path) * 31) + Anchor.GetHashCode();
        // Stryker disable once Block : hashing the path and anchor alone still gives equal maps equal hashes.
        foreach (var segment in _segments)
        {
            // Stryker disable once Arithmetic : equal maps still hash equally; GetHashCode promises nothing more.
            hash = unchecked((hash * 31) + segment.GetHashCode());
        }

        return hash;
    }

    /// <summary>A run of fragment characters copied, one for one, from a run of document characters on one line.</summary>
    internal readonly record struct Segment(int FragmentLine, int FragmentColumn, int DocumentLine, int DocumentColumn, int Length);
}
