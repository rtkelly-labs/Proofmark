using Proofmark.Expressions;

namespace Proofmark.Backends.Running;

/// <summary>Which calls are CEL's own, so a claim's other calls are the backend's.</summary>
internal static class CelNames
{
    private static readonly HashSet<string> Functions = new(StringComparer.Ordinal)
    {
        "size", "int", "uint", "double", "string", "bytes", "bool", "dyn", "type", "timestamp", "duration",
        "optional.of", "optional.none", "optional.ofNonZeroValue",
    };

    private static readonly HashSet<string> Methods = new(StringComparer.Ordinal)
    {
        "size", "contains", "startsWith", "endsWith", "matches", "hasValue", "value", "or", "orValue",
        "getFullYear", "getMonth", "getDate", "getDayOfMonth", "getDayOfWeek", "getDayOfYear", "getHours", "getMinutes", "getSeconds", "getMilliseconds",
    };

    /// <summary>Whether CEL defines the call: an operator, a function such as <c>size(x)</c> or a method such as <c>x.size()</c>.</summary>
    public static bool Defines(CallExpr call) =>
        !IsName(call.Function) || (call.Target is null ? Functions : Methods).Contains(call.Function) || Functions.Contains(Dotted(call) ?? "");

    /// <summary>Whether everything an expression calls is CEL's, so CEL can evaluate it whole.</summary>
    public static bool Only(Expr expression) => expression switch
    {
        CallExpr call => Defines(call) && (call.Target is null || Dotted(call) is not null || Only(call.Target)) && call.Arguments.All(Only),
        SelectExpr select => Only(select.Operand),
        ListExpr list => list.Elements.All(Only),
        MapExpr map => map.Entries.All(static entry => Only(entry.Key) && Only(entry.Value)),
        ComprehensionExpr loop => Only(loop.Range) && loop.Macro.Arguments.All(Only),
        LambdaExpr => false,
        _ => true,
    };

    /// <summary>The names an expression reads, a macro's own variables included.</summary>
    public static IEnumerable<string> Read(Expr expression) => expression switch
    {
        IdentifierExpr name => [name.Name],
        CallExpr call => (call.Target is null ? [] : Read(call.Target)).Concat(call.Arguments.SelectMany(Read)),
        SelectExpr select => Read(select.Operand),
        ListExpr list => list.Elements.SelectMany(Read),
        MapExpr map => map.Entries.SelectMany(static entry => Read(entry.Key).Concat(Read(entry.Value))),
        ComprehensionExpr loop => Read(loop.Range).Concat(loop.Macro.Arguments.SelectMany(Read)),
        _ => [],
    };

    /// <summary>The parts of an expression that spell a dotted name, such as <c>Kit.version</c>: each may be a member.</summary>
    public static IEnumerable<Expr> Dots(Expr expression) => expression switch
    {
        SelectExpr select => Dots(select.Operand).Prepend(select),
        CallExpr { Target: { } target } call => Dots(target).Concat(call.Arguments.SelectMany(Dots)).Prepend(call),
        CallExpr call => call.Arguments.SelectMany(Dots),
        ListExpr list => list.Elements.SelectMany(Dots),
        MapExpr map => map.Entries.SelectMany(static entry => Dots(entry.Key).Concat(Dots(entry.Value))),
        ComprehensionExpr loop => Dots(loop.Range).Concat(loop.Macro.Arguments.SelectMany(Dots)),
        _ => [],
    };

    /// <summary>The dotted name an expression spells, such as <c>shop.Cart</c>; null when it spells none.</summary>
    public static string? Dotted(Expr expression) => expression switch
    {
        CallExpr call => call.Target is null ? call.Function : Path(call.Target) is { } target ? $"{target}.{call.Function}" : null,
        _ => Path(expression),
    };

    private static string? Path(Expr expression) => expression switch
    {
        IdentifierExpr name => name.Name,
        SelectExpr { IsTest: false } select when Path(select.Operand) is { } operand => $"{operand}.{select.Field}",
        _ => null,
    };

    private static bool IsName(string function) => char.IsLetter(function[0]) || (function[0] == '_' && function.Length > 1 && char.IsLetterOrDigit(function[1]));
}
