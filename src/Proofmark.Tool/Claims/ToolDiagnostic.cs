namespace Proofmark.Tool.Claims;

/// <summary>A diagnostic as an IDE shows it: where, how bad, its code and its message.</summary>
/// <param name="File">The file's full path, or the project's when the diagnostic has no file.</param>
/// <param name="Line">Its line, from 1; 0 when it has no position.</param>
/// <param name="Column">Its column, from 1; 0 when it has no position.</param>
/// <param name="Severity"><c>error</c>, <c>warning</c> or <c>info</c>.</param>
/// <param name="Code">Its code, such as <c>PM0520</c>.</param>
/// <param name="Message">Its message.</param>
/// <param name="Bound">Whether the claim was bound; a docs fence is parsed only, and says so.</param>
internal sealed record ToolDiagnostic(string File, int Line, int Column, string Severity, string Code, string Message, bool Bound)
{
    /// <summary>The severity of an error.</summary>
    public const string Error = "error";

    /// <summary>The severity of a warning.</summary>
    public const string Warning = "warning";

    /// <summary>Whether it fails a check.</summary>
    public bool IsError => Severity == Error;

    /// <summary>The order output lists diagnostics in: by file, then position, then code.</summary>
    public static IComparer<ToolDiagnostic> Order { get; } = Comparer<ToolDiagnostic>.Create(static (a, b) =>
    {
        var file = string.CompareOrdinal(a.File, b.File);
        var line = a.Line.CompareTo(b.Line);
        var column = a.Column.CompareTo(b.Column);
        return file != 0 ? file : line != 0 ? line : column != 0 ? column : string.CompareOrdinal(a.Code, b.Code);
    });

    /// <summary>The key two reports of one diagnostic share, so a build's two frameworks or a parse and a bind report it once.</summary>
    public (string, int, int, string) Key => (File, Line, Column, Code);
}
