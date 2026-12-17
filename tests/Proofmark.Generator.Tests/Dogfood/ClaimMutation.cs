using System.Globalization;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Generator.Tests.Dogfood;

/// <summary>
/// Alters a claim's expected value so it no longer holds: the first literal in it, depth first, becomes another (an
/// int or uint one more, a double one more, a bool flipped, a string with one more character). A dogfood claim that
/// still passes when altered checks nothing (Spec/Sweep/Dogfooding, L4).
/// <code>
/// "Of(3)" --> "Of(4)"
/// "[1, 3]" --> "[2, 3]"
/// "\"ab\"" --> "\"abx\""
/// </code>
/// </summary>
internal static class ClaimMutation
{
    /// <summary>The expected text with its first literal altered, or <see langword="null"/> when it holds none.</summary>
    public static string? Mutate(string expected)
    {
        var parsed = Parser.Parse(expected);
        if (parsed.Expression is null || First(parsed.Expression) is not { } constant)
        {
            return null;
        }

        var literal = expected[constant.Span.Start..constant.Span.End];
        var altered = constant.Value switch
        {
            IntValue i => (i.Number + 1).ToString(CultureInfo.InvariantCulture),
            UintValue u => $"{u.Number + 1}u",
            DoubleValue d => (d.Number + 1).ToString("0.0###", CultureInfo.InvariantCulture),
            BoolValue b => b.Truth ? "false" : "true",
            _ => literal[..^1] + "x" + literal[^1],
        };
        return expected[..constant.Span.Start] + altered + expected[constant.Span.End..];
    }

    private static ConstantExpr? First(Expr expression) => expression switch
    {
        ConstantExpr constant => constant,
        CallExpr call => (call.Target is { } target ? First(target) : null) ?? call.Arguments.Select(First).FirstOrDefault(static c => c is not null),
        ListExpr list => list.Elements.Select(First).FirstOrDefault(static c => c is not null),
        MapExpr map => map.Entries.Select(static e => First(e.Key) ?? First(e.Value)).FirstOrDefault(static c => c is not null),
        _ => null,
    };
}
