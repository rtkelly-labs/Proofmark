using System.Text;

namespace Proofmark.Expressions;

/// <summary>
/// Why a text was refused: a stable code, one sentence in Proofmark's words (with a hint when the fix is known),
/// and where it went wrong. Diagnostics are values: no public entry point throws for bad input.
/// </summary>
/// <example>
/// <code>
/// Parser.Parse("1 +").Diagnostics[0].ToString() ──▶ "PM0103 expected a value after '+', but the expression ended"
/// Parser.Parse("1 +").Diagnostics[0].Render()   ──▶ "error PM0103 at 1:4\n1 +\n   ^ expected a value after '+', but the expression ended"
/// </code>
/// </example>
public sealed class Diagnostic
{
    /// <summary>The longest stretch of the source line a rendered diagnostic shows.</summary>
    internal const int EchoLimit = 60;

    private readonly string _line;
    private readonly int _lineColumn;
    private readonly Func<string, string> _message;

    /// <summary>A diagnostic about a span of a source. Other Proofmark layers (scenarios, claims, the generator) make their own.</summary>
    /// <param name="code">The stable code, such as <c>PM0103</c>.</param>
    /// <param name="message">One sentence in Proofmark's words, with a hint after a semicolon when the fix is known.</param>
    /// <param name="source">The text the span points into, with its host position.</param>
    /// <param name="span">The characters at fault.</param>
    public Diagnostic(string code, string message, Source source, Span span)
        : this(code, source, span, null, _ => message)
    {
    }

    /// <summary>
    /// A diagnostic whose message names another place in the source, such as where an unclosed block opens. The place
    /// is kept as <see cref="Related"/>, so a host can name it in its own document through <see cref="MessageWith"/>.
    /// </summary>
    /// <param name="code">The stable code, such as <c>PM0104</c>.</param>
    /// <param name="source">The text the spans point into, with its host position.</param>
    /// <param name="span">The characters at fault.</param>
    /// <param name="related">The other place the message names, or <c>null</c> for none.</param>
    /// <param name="message">The message, given the other place as text: <c>at =&gt; $"'(' at {at} is never closed"</c>.</param>
    public Diagnostic(string code, Source source, Span span, Span? related, Func<string, string> message)
    {
        source ??= new Source(string.Empty);
        Code = code;
        Span = span;
        Position = source.Locate(span.Start);
        Related = related is { } place ? source.Locate(place.Start) : null;
        (_line, _lineColumn) = source.LineAt(span.Start);
        _message = message;
        Message = message(Related?.ToString() ?? string.Empty);
    }

    /// <summary>The stable code, such as <c>PM0103</c>; each code is listed in <c>docs/12-errors.md</c>.</summary>
    public string Code { get; }

    /// <summary>The sentence that says what was expected and what was found, without the code.</summary>
    public string Message { get; }

    /// <summary>The characters at fault, as offsets into the source text.</summary>
    public Span Span { get; }

    /// <summary>The host line and column of the fault; columns count UTF-16 code units, as Roslyn does.</summary>
    public Position Position { get; }

    /// <summary>
    /// The host line and column of another place the message names, such as where an unclosed <c>(</c> opens; <c>null</c>
    /// when it names none. A host that maps <see cref="Position"/> into its document maps this the same way.
    /// </summary>
    public Position? Related { get; }

    /// <summary>The message with <see cref="Related"/> written by the host, which knows where it is in its document.</summary>
    /// <param name="place">Writes a position, such as <c>p =&gt; $"pets.feature:{p.Line + 4}:{p.Column}"</c>.</param>
    /// <returns>The message naming the host's place; <see cref="Message"/> when it names no other position.</returns>
    public string MessageWith(Func<Position, string> place)
        => Related is { } related && place is not null ? _message(place(related)) : Message;

    /// <summary>The code and the message.</summary>
    /// <returns><c>PM0103 expected a value after '+', but the expression ended</c>.</returns>
    public override string ToString() => $"{Code} {Message}";

    /// <summary>
    /// The diagnostic as a reader sees it: the code and position, the source line (at most 60 characters of it),
    /// and a caret under the fault followed by the message.
    /// </summary>
    /// <returns>Three lines, joined with <c>\n</c>.</returns>
    public string Render()
    {
        var (shown, caret) = Window(_line, _lineColumn);
        return new StringBuilder()
            .Append("error ").Append(Code).Append(" at ").Append(Position.ToString()).Append('\n')
            .Append(shown).Append('\n')
            .Append(' ', caret).Append("^ ").Append(Message)
            .ToString();
    }

    /// <summary>At most <see cref="EchoLimit"/> characters of a line, chosen to keep the caret in view.</summary>
    private static (string Shown, int Caret) Window(string line, int column)
    {
        // Stryker disable once Equality : a line of exactly the limit windows from its start, which shows it whole
        if (line.Length <= EchoLimit)
        {
            return (line, column);
        }

        var start = Math.Max(0, Math.Min(column - (EchoLimit / 2), line.Length - EchoLimit));
        return (line.Substring(start, EchoLimit), column - start);
    }
}
