using Microsoft.CodeAnalysis;
using Proofmark.Claims.Headers;

namespace Proofmark.Generator.DocClaims;

/// <summary>
/// A header's type names (<see cref="ClaimTypeName"/>) against the compilation's types: whether one matches a
/// parameter's type, and a type printed as a claim writes it, so a printed type reads back as one that matches it.
/// </summary>
internal static class ClaimTypeNames
{
    /// <summary>Whether <paramref name="type"/> is a type <paramref name="name"/> matches: a hole matches any.</summary>
    public static bool Matches(ClaimTypeName name, ITypeSymbol type) => name switch
    {
        NamedTypeName named => Matches(named, type),
        ArrayTypeName array => type is IArrayTypeSymbol symbol && symbol.Rank == array.Rank && Matches(array.Element, symbol.ElementType),

        // int? is Nullable[int]; string? is a string.
        NullableTypeName nullable => type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? Matches(nullable.Inner, ((INamedTypeSymbol)type).TypeArguments[0])
            : type.IsReferenceType && Matches(nullable.Inner, type),
        _ => true,
    };

    /// <summary>
    /// The type as a claim writes it: C#'s keyword, else its name, with its type arguments in square brackets; a type
    /// parameter is a hole, <c>_</c>, as a claim never names one.
    /// </summary>
    public static string Print(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => "_",
        IArrayTypeSymbol array => Print(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]",
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable => Print(nullable.TypeArguments[0]) + "?",
        _ when Keyword(type.SpecialType) is { } keyword => keyword,
        INamedTypeSymbol { TypeArguments.Length: > 0 } generic => generic.Name + "[" + string.Join(", ", generic.TypeArguments.Select(Print)) + "]",
        _ => type.Name,
    };

    /// <summary>C#'s keyword for a special type: <c>int</c> for <see cref="int"/>; null for any other.</summary>
    public static string? Keyword(SpecialType type) => type switch
    {
        SpecialType.System_Boolean => "bool",
        SpecialType.System_Byte => "byte",
        SpecialType.System_SByte => "sbyte",
        SpecialType.System_Int16 => "short",
        SpecialType.System_UInt16 => "ushort",
        SpecialType.System_Int32 => "int",
        SpecialType.System_UInt32 => "uint",
        SpecialType.System_Int64 => "long",
        SpecialType.System_UInt64 => "ulong",
        SpecialType.System_Char => "char",
        SpecialType.System_Single => "float",
        SpecialType.System_Double => "double",
        SpecialType.System_Decimal => "decimal",
        SpecialType.System_String => "string",
        SpecialType.System_Object => "object",
        _ => null,
    };

    /// <summary>A name matches its keyword's type, or a type of its name within the containers its qualifiers name, with matching type arguments.</summary>
    private static bool Matches(NamedTypeName named, ITypeSymbol type)
    {
        var parts = named.Parts;
        var name = parts[parts.Count - 1];
        if (parts.Count == 1 && named.Arguments.Count == 0 && Keyword(type.SpecialType) is { } keyword)
        {
            return keyword == name;
        }

        if (type.Name != name || (type is ITypeParameterSymbol && parts.Count > 1))
        {
            return false;
        }

        // Each qualifier names the type's container, innermost first: Text.InstantPattern, NodaTime.Text.InstantPattern.
        ISymbol? container = type.ContainingType ?? (ISymbol?)type.ContainingNamespace;
        for (var part = parts.Count - 2; part >= 0; part--)
        {
            // The global namespace, named "", ends every walk: no part is empty.
            if (container!.Name != parts[part])
            {
                return false;
            }

            container = container.ContainingType ?? (ISymbol?)container.ContainingNamespace;
        }

        var arguments = type is INamedTypeSymbol generic ? generic.TypeArguments : [];
        return arguments.Length == named.Arguments.Count && named.Arguments.Zip(arguments, Matches).All(same => same);
    }
}
