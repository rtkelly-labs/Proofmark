using Proofmark.Expressions;

namespace Proofmark.Fuzz;

/// <summary>
/// Every diagnostic must point inside the text it was given: a line the text has, and a column on that line or just
/// past its end. <see cref="Source"/> clamps, so a wrong span would still render; this checks the position itself.
/// </summary>
internal static class Positions
{
    public static void RequireInside(IEnumerable<Diagnostic> diagnostics, string text, Position start, string law)
    {
        var lines = text.Split('\n');
        foreach (var diagnostic in diagnostics)
        {
            var at = diagnostic.Position;
            var index = at.Line - start.Line;
            var first = index == 0 ? start.Column : 1;
            var inside = index >= 0 && index < lines.Length && at.Column >= first && at.Column <= first + lines[index].Length;
            OracleException.Require(inside, $"{law}: {diagnostic.Code} at {at} is outside the text", text, diagnostic.Render());
            OracleException.Require(diagnostic.Span.Start >= 0 && diagnostic.Span.End >= diagnostic.Span.Start, $"{law}: {diagnostic.Code} has a reversed span {diagnostic.Span}", text);
            OracleException.Require(diagnostic.Render().Length > 0, $"{law}: {diagnostic.Code} renders empty", text);
        }
    }
}
