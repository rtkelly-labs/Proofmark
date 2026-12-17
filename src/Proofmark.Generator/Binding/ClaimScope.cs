using Microsoft.CodeAnalysis;
using Proofmark.Generator.DocClaims;

namespace Proofmark.Generator.Binding;

/// <summary>
/// What a claim's names can mean, read from the compilation once per run: the classes registered with
/// <c>[assembly: ProofmarkFunctions(typeof(...))]</c> and their public static members. Nothing else is in scope beyond
/// the documented member itself, so no name binds by accident.
/// <code>
/// [assembly: ProofmarkFunctions(typeof(ResultTags))], ResultTags.Some&lt;T&gt;(T value) ──▶ "Some" means global::Lib.ResultTags.Some
/// </code>
/// </summary>
internal sealed class ClaimScope
{
    /// <summary>The registration attribute's metadata name.</summary>
    public const string Attribute = "Proofmark.Testing.ProofmarkFunctionsAttribute";

    private readonly Dictionary<string, List<Registered>> _names;

    private ClaimScope(Dictionary<string, List<Registered>> names) => _names = names;

    /// <summary>The registrations of <paramref name="compilation"/>'s own assembly.</summary>
    public static ClaimScope Of(Compilation compilation)
    {
        var names = new Dictionary<string, List<Registered>>(StringComparer.Ordinal);
        var types = compilation.Assembly.GetAttributes()
            .Where(attribute => attribute.AttributeClass?.ToDisplayString() == Attribute)
            .SelectMany(attribute => attribute.ConstructorArguments)
            .SelectMany(argument => argument.Kind == TypedConstantKind.Array ? argument.Values : [argument])
            .Select(argument => argument.Value)
            .OfType<INamedTypeSymbol>()
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var type in types)
        {
            var members = type.GetMembers()
                .Where(member => member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IFieldSymbol)
                .Where(member => member is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, CanBeReferencedByName: true });
            foreach (var group in members.GroupBy(member => member.Name, StringComparer.Ordinal))
            {
                var value = group.FirstOrDefault(member => member is IPropertySymbol or IFieldSymbol);
                var registered = new Registered(
                    Display(type),
                    group.Key,
                    IsMethod: group.Any(member => member is IMethodSymbol),
                    IsValue: value is not null || group.Any(member => member is IMethodSymbol { Parameters.Length: 0 }),
                    ValueIsCall: value is null);
                if (!names.TryGetValue(group.Key, out var list))
                {
                    names[group.Key] = list = [];
                }

                list.Add(registered);
            }
        }

        return new ClaimScope(names);
    }

    /// <summary>The registered members called <paramref name="name"/>, one per class: none, one, or an ambiguity.</summary>
    public IReadOnlyList<Registered> Find(string name) => _names.TryGetValue(name, out var list) ? list : [];

    /// <summary>A type as generated code names it: <c>global::Lib.ResultTags</c>.</summary>
    public static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
}

/// <summary>A registered member: its class, its name, and how a claim can use it.</summary>
/// <param name="Type">The registered class: <c>global::Lib.ResultTags</c>.</param>
/// <param name="Name">The member's name.</param>
/// <param name="IsMethod">Whether it is a method, called with arguments.</param>
/// <param name="IsValue">Whether a bare name means it: a property, a field, or a method with no parameters.</param>
/// <param name="ValueIsCall">Whether the bare name is a call, <c>None()</c>, because no property or field has it.</param>
internal sealed record Registered(string Type, string Name, bool IsMethod, bool IsValue, bool ValueIsCall);

/// <summary>
/// The member a claim block documents, as values: how a claim's call reaches it. A claim with inputs calls it with
/// them; a static or extension method takes them in parameter order, an instance member on the first.
/// </summary>
/// <param name="Type">The containing type as generated code names it.</param>
/// <param name="Name">The member's name: <c>Add</c>; a constructor's is its type's.</param>
/// <param name="Kind">What the member is.</param>
/// <param name="IsStatic">Whether it is static (an extension method is).</param>
/// <param name="IsExtension">Whether it is an extension method.</param>
/// <param name="Parameters">Its parameter names, in order.</param>
/// <param name="Namespace">The containing type's namespace, for its extension methods.</param>
/// <param name="DocId">Its documentation ID.</param>
/// <param name="Display">How messages name it: <c>Calc.Add(int, int)</c>.</param>
internal sealed record DocTarget(
    string Type,
    string Name,
    DocMemberKind Kind,
    bool IsStatic,
    bool IsExtension,
    IReadOnlyList<string> Parameters,
    string Namespace,
    string DocId,
    string Display)
{
    /// <summary>Whether it is a user-defined conversion operator, whose claims convert their operand: <c>"SAVE10" ──▶ Some("SAVE10")</c>.</summary>
    public bool IsConversion { get; init; }

    /// <summary>The target for <paramref name="symbol"/>.</summary>
    public static DocTarget Of(ISymbol symbol, DocMemberKind kind, string name) => new(
        ClaimScope.Display(symbol.ContainingType),
        name,
        kind,
        symbol.IsStatic,
        symbol is IMethodSymbol { IsExtensionMethod: true },
        symbol is IMethodSymbol method ? [.. method.Parameters.Select(p => p.Name)] : [],
        symbol.ContainingNamespace.IsGlobalNamespace ? "" : symbol.ContainingNamespace.ToDisplayString(),
        symbol.GetDocumentationCommentId()!,
        symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat))
    {
        IsConversion = symbol is IMethodSymbol { MethodKind: MethodKind.Conversion },
    };
}
