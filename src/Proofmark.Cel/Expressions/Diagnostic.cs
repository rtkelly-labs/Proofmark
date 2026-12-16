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

    /// <summary>A diagnostic about a span of a source. Other Proofmark layers (scenarios, claims, the generator) make their own.</summary>
    /// <param name="code">The stable code, such as <c>PM0103</c>.</param>
    /// <param name="message">One sentence in Proofmark's words, with a hint after a semicolon when the fix is known.</param>
    /// <param name="source">The text the span points into, with its host position.</param>
    /// <param name="span">The characters at fault.</param>
    public Diagnostic(string code, string message, Source source, Span span)
    {
        source ??= new Source(string.Empty);
        Code = code;
        Message = message;
        Span = span;
        Position = source.Locate(span.Start);
        (_line, _lineColumn) = source.LineAt(span.Start);
    }

    /// <summary>The stable code, such as <c>PM0103</c>; each code is listed in <c>docs/errors.md</c>.</summary>
    public string Code { get; }

    /// <summary>The sentence that says what was expected and what was found, without the code.</summary>
    public string Message { get; }

    /// <summary>The characters at fault, as offsets into the source text.</summary>
    public Span Span { get; }

    /// <summary>The host line and column of the fault; columns count UTF-16 code units, as Roslyn does.</summary>
    public Position Position { get; }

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
        if (line.Length <= EchoLimit)
        {
            return (line, column);
        }

        var start = Math.Max(0, Math.Min(column - (EchoLimit / 2), line.Length - EchoLimit));
        return (line.Substring(start, EchoLimit), column - start);
    }
}
