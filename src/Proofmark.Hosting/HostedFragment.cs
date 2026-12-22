namespace Proofmark.Hosting;

/// <summary>What a fragment's text is, which decides the parser that reads it.</summary>
public enum FragmentKind
{
    /// <summary>
    /// One-line claims, one per line: <c>Some(2) -- Map(x => x + 1) --&gt; Some(3)</c>.
    /// </summary>
    Claims,

    /// <summary>
    /// Gherkin: a feature, or scenarios without one, with expressions in its steps and cells.
    /// </summary>
    Gherkin,
}

/// <summary>
/// Proofmark text a host found in a document: claims or Gherkin, as written, with a map back to the document.
/// A host only finds text; Proofmark's own parsers read it, so a hosted scenario gives the same record as one in a
/// <c>.feature</c> file, and a host adds no grammar.
/// <code>
/// add.yaml:  add:
///              - 1, 2 ── add(a, b) ──▶ 3
/// ──▶ HostedFragment(Claims, subject: "add", "1, 2 ── add(a, b) ──▶ 3", map to add.yaml:2:5)
/// </code>
/// </summary>
/// <param name="Kind">What the text is.</param>
/// <param name="Subject">The operation the host found it on, when it knows one; otherwise null.</param>
/// <param name="Text">The text, unescaped and with the document's indentation taken off; lines end in <c>\n</c>.</param>
/// <param name="Map">Where each character of the text came from.</param>
public sealed record HostedFragment(FragmentKind Kind, string? Subject, string Text, SourceMap Map)
{
    /// <summary>
    /// Maps a position in <see cref="Text"/> to the document: what turns a parser's diagnostic on the fragment into
    /// one on the file.
    /// </summary>
    /// <param name="line">The fragment line, from 1.</param>
    /// <param name="column">The fragment column, from 1.</param>
    /// <returns>The document location.</returns>
    public SourceLocation Locate(int line, int column) => Map.Locate(line, column);
}
