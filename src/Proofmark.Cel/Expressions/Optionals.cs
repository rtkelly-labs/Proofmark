namespace Proofmark.Expressions;

/// <summary>
/// The functions CEL's optional types name in the <c>optional</c> namespace. <c>optional.of(x)</c> parses as a call of
/// <c>of</c> on the name <c>optional</c>, as in cel-go; the checker and the evaluator resolve it to the function, which wins
/// over any variable named <c>optional</c>, as a qualified function does in CEL.
/// </summary>
internal static class Optionals
{
    public const string Of = "optional.of";
    public const string OfNonZeroValue = "optional.ofNonZeroValue";
    public const string None = "optional.none";

    /// <summary>The macros over an optional: <c>m.?k.optMap(v, v + 1)</c>, <c>m.?k.optFlatMap(v, v.?sub)</c>.</summary>
    public static bool IsMacro(string name) => name is "optMap" or "optFlatMap";

    /// <summary>The call as the namespaced function it names (<c>optional.of(x)</c>), or <c>null</c> when it names none.</summary>
    public static CallExpr? Qualified(CallExpr call)
        => call.Target is IdentifierExpr { Name: "optional" or ".optional" } && call.Function is "of" or "ofNonZeroValue" or "none"
            ? new CallExpr(null, "optional." + call.Function, call.Arguments, call.Span, call.Names)
            : null;
}
