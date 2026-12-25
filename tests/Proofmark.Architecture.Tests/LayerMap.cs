namespace Proofmark.Architecture.Tests;

// The layer map: Proofmark's architecture, declared once. Layering and CelIsolation generate every rule from it, so to
// change the architecture change this file; a type that breaks it is named with the dependency it should not have.
//   level 0  Proofmark.Cel        the CEL engine: the BCL alone (an explicit System.* allowlist), nothing named Proofmark
//   level 1  Proofmark.Claims     the claims language, on the engine's seam
//   level 0  Proofmark.Hosting    the host seam: the BCL alone, with its own document positions
//   level 2  Proofmark.Generator  the C# backend: Claims, the engine's seam, and Roslyn
//   level 2  Proofmark.Backends   every other language's engine: Claims and the engine's seam, and a backend process
//   level 3  Proofmark.Tool       the native AOT CLI, when present: Cel, Claims and Backends, no Roslyn
//   level 3  Proofmark.Testing    the runtime of generated tests: no Proofmark assembly; its package ships the generator
// A layer references only layers below it, so there is no cycle. Seam lists the engine types a layer may use, and an
// entry nothing uses fails, so a seam only narrows. Foreign is what a layer takes beyond the BCL, by assembly name.

/// <summary>
/// One src assembly in the layer map.
/// </summary>
/// <param name="Assembly">The assembly's name.</param>
/// <param name="Level">Its height: 0 is the bottom, and it references only lower levels.</param>
/// <param name="Namespaces">Where its types live: <c>X.**</c> is X and every namespace under it, and a bare name is that one alone.</param>
internal sealed record Layer(string Assembly, int Level, string[] Namespaces)
{
    /// <summary>The Proofmark assemblies it may reference.</summary>
    public string[] MayReference { get; init; } = [];

    /// <summary>The assemblies beyond the BCL it may reference, by name or name prefix.</summary>
    public string[] Foreign { get; init; } = [];

    /// <summary>The engine types it may use, by full name; a nested type counts as its outermost type.</summary>
    public string[] Seam { get; init; } = [];

    /// <summary>The BCL namespaces its types may use, or null for any namespace of the BCL's assemblies.</summary>
    public string[]? Bcl { get; init; }

    /// <summary>Single BCL types its types may use outside <see cref="Bcl"/>'s namespaces, each for a stated reason.</summary>
    public string[] BclTypes { get; init; } = [];

    /// <summary>The assemblies its package ships beside it as analyzers, with what they reference.</summary>
    public string[] Ships { get; init; } = [];

    /// <summary>Whether the assembly is only checked when present: one built on another branch.</summary>
    public bool Optional { get; init; }
}

/// <summary>The layer map itself: every src assembly, bottom first.</summary>
internal static class LayerMap
{
    /// <summary>The engine, which every other layer reaches only through its seam.</summary>
    public const string Engine = "Proofmark.Cel";

    /// <summary>
    /// Attributes the compiler needs on netstandard2.0, declared by each assembly that targets it in the BCL's own
    /// namespaces (src/*/Polyfills).
    /// </summary>
    private static readonly string[] Polyfills = ["System.Diagnostics.CodeAnalysis", "System.Runtime.CompilerServices"];

    /// <summary>
    /// The types compiled from src/Shared into each layer that declares their namespace. ArchUnitNET knows a type by its
    /// full name, so it reads every copy as the first assembly's: a layer's use of one counts as its own when it
    /// declares the namespace, and otherwise as the engine's (Claims, which reads the engine's copy).
    /// </summary>
    public static readonly string[] Linked = ["Proofmark.Excerpt"];

    public static readonly Layer[] Layers =
    [
        new(Engine, 0,
            // TODO: the engine is CEL.NET, and its namespaces and assembly take that name in Astra's split; until then
            // these three are its own, and any other Proofmark namespace is refused (CelIsolation), Proofmark.Excerpt included.
            ["Proofmark.Expressions", "Proofmark.Values", "Proofmark.Evaluation", .. Polyfills])
        {
            Bcl =
            [
                "System", "System.Collections", "System.Collections.Generic", "System.Collections.ObjectModel",
                "System.Diagnostics", "System.Diagnostics.CodeAnalysis", "System.Globalization", "System.Linq",
                "System.Runtime.CompilerServices", "System.Runtime.InteropServices", "System.Text",
                "System.Text.RegularExpressions",
            ],
            BclTypes =
            [
                // The attribute the compiler writes for an indexer (Prefix<T>), not reflection.
                "System.Reflection.DefaultMemberAttribute",
                // The interface the engine's own control-flow exceptions (Spent, Slow, Refusal) inherit from Exception.
                "System.Runtime.Serialization.ISerializable",
                // Values/Time.cs catches TimeZoneInfo's SecurityException when a zone can't be read.
                "System.Security.SecurityException",
            ],
        },
        new("Proofmark.Claims", 1, ["Proofmark.Claims.**", .. Polyfills])
        {
            MayReference = [Engine],
            Seam =
            [
                // TODO(Astra's split): Claims links src/Shared/Excerpt.cs and makes its own PM diagnostic, mapping the
                // engine's; then Excerpt leaves this list and Diagnostic is read, never made.
                "Proofmark.Excerpt", "Proofmark.Expressions.Diagnostic",
                "Proofmark.Expressions.Expr", "Proofmark.Expressions.Lexer", "Proofmark.Expressions.LexResult",
                "Proofmark.Expressions.Parser", "Proofmark.Expressions.ParseResult", "Proofmark.Expressions.Position",
                "Proofmark.Expressions.Source", "Proofmark.Expressions.Span", "Proofmark.Expressions.Token",
                "Proofmark.Expressions.TokenKind",
            ],
        },
        // A host adopts Proofmark.Hosting with nothing behind it: the claims it writes are read by the generator.
        new("Proofmark.Hosting", 0, ["Proofmark.Hosting.**", "Proofmark", .. Polyfills]),
        new("Proofmark.Generator", 2, ["Proofmark.Generator.**", "Proofmark", .. Polyfills])
        {
            MayReference = [Engine, "Proofmark.Claims"],
            // Roslyn, and the immutable collections it brings on netstandard2.0.
            Foreign = ["Microsoft.CodeAnalysis", "System.Collections.Immutable"],
            // TODO: once the claim IR lands the generator consumes only the IR, and this seam empties.
            Seam =
            [
                "Proofmark.Expressions.CallExpr", "Proofmark.Expressions.Checker", "Proofmark.Expressions.CheckResult",
                "Proofmark.Expressions.ComprehensionExpr", "Proofmark.Expressions.ConstantExpr",
                "Proofmark.Expressions.Diagnostic", "Proofmark.Expressions.Expr", "Proofmark.Expressions.ExprType",
                "Proofmark.Expressions.IdentifierExpr", "Proofmark.Expressions.LambdaExpr",
                "Proofmark.Expressions.ListExpr", "Proofmark.Expressions.MacroRules", "Proofmark.Expressions.MapEntry",
                "Proofmark.Expressions.MapExpr", "Proofmark.Expressions.OperatorRules", "Proofmark.Expressions.Position",
                "Proofmark.Expressions.SelectExpr", "Proofmark.Expressions.Shape", "Proofmark.Expressions.Source",
                "Proofmark.Expressions.Span", "Proofmark.Expressions.TypeKind", "Proofmark.Expressions.TypeRules",
                "Proofmark.Values.BoolValue", "Proofmark.Values.BytesValue", "Proofmark.Values.DoubleValue",
                "Proofmark.Values.IntValue", "Proofmark.Values.StringValue", "Proofmark.Values.UintValue",
                "Proofmark.Values.Value",
            ],
        },
        new("Proofmark.Backends", 2, ["Proofmark.Backends.**", "Proofmark"])
        {
            MayReference = [Engine, "Proofmark.Claims"],
            // It reads a claim's expressions and evaluates the parts that call no backend member.
            Seam =
            [
                "Proofmark.Evaluation.Evaluator",
                "Proofmark.Expressions.CallExpr", "Proofmark.Expressions.ComprehensionExpr", "Proofmark.Expressions.ConstantExpr",
                "Proofmark.Expressions.Expr", "Proofmark.Expressions.IdentifierExpr", "Proofmark.Expressions.LambdaExpr",
                "Proofmark.Expressions.ListExpr", "Proofmark.Expressions.MapEntry",
                "Proofmark.Expressions.MapExpr", "Proofmark.Expressions.ParseResult", "Proofmark.Expressions.Parser", "Proofmark.Expressions.Position",
                "Proofmark.Expressions.SelectExpr", "Proofmark.Expressions.Span",
                "Proofmark.Values.BoolValue", "Proofmark.Values.BytesValue", "Proofmark.Values.DoubleValue",
                "Proofmark.Values.DurationValue", "Proofmark.Values.ErrorValue", "Proofmark.Values.IntValue",
                "Proofmark.Values.ListValue", "Proofmark.Values.MapValue", "Proofmark.Values.StringValue",
                "Proofmark.Values.TimestampValue", "Proofmark.Values.UintValue", "Proofmark.Values.Value",
                "Proofmark.Values.ValueOperations",
            ],
        },
        new("Proofmark.Tool", 3, ["Proofmark.Tool.**", "Proofmark"])
        {
            // The CLI reads claims through Claims; it never holds a compilation.
            MayReference = [Engine, "Proofmark.Claims", "Proofmark.Backends"],
            Optional = true,
            Seam =
            [
                // TODO: becomes Claims' PM diagnostic in the CEL.NET split. ClaimParser's parse diagnostics, which check
                // and explain print at the file's own lines.
                "Proofmark.Expressions.Diagnostic",
                // The origin given to ClaimParser, and the line and column of a claim diagnostic.
                "Proofmark.Expressions.Position",
            ],
        },
        new("Proofmark.Testing", 3, ["Proofmark.Testing.**", "Proofmark"])
        {
            // Generated tests reference Testing alone; its package carries the generator into the compiler.
            Ships = ["Proofmark.Generator"],
        },
    ];

    /// <summary>The layer of an assembly the map names.</summary>
    public static Layer Of(string assembly) => Layers.Single(layer => layer.Assembly == assembly);

    /// <summary>Whether a namespace is one a layer declares.</summary>
    public static bool Owns(Layer layer, string ns) =>
        layer.Namespaces.Any(pattern => pattern.EndsWith(".**", StringComparison.Ordinal)
            ? ns == pattern[..^3] || ns.StartsWith(pattern[..^2], StringComparison.Ordinal)
            : ns == pattern);

    /// <summary>An assembly with everything beneath it, by what it may reference.</summary>
    public static IEnumerable<string> WithBeneath(string assembly) =>
        Of(assembly).MayReference.SelectMany(WithBeneath).Prepend(assembly).Distinct();
}
