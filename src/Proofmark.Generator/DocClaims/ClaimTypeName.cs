using Microsoft.CodeAnalysis;

namespace Proofmark.Generator.DocClaims;

/// <summary>
/// A type as a claim writes it, in square-bracket type-argument grammar, with <c>_</c> for a type to infer:
/// <code>
/// int, string, decimal          C#'s keyword for a .NET type
/// LocalDate, NodaTime.LocalDate a name, qualified as far as it needs to be
/// IEnumerable[int], Func[_, _]  type arguments in square brackets; _ is a hole, any type
/// int[], int[,]                 an array, of any rank
/// int?                          a nullable value type, or a reference type
/// </code>
/// Parsed from a <c>.claims</c> header, matched against a member's parameter types, and printed from one, so a
/// printed type reads back as the same type: <see cref="Print(ITypeSymbol)"/> then <see cref="Parse"/> matches it.
/// </summary>
internal abstract record ClaimTypeName
{
    private ClaimTypeName()
    {
    }

    /// <summary>The hole, <c>_</c>: any type.</summary>
    public static ClaimTypeName Hole { get; } = new HoleName();

    /// <summary>
    /// Reads a type from <paramref name="text"/> at <paramref name="at"/>, moving past it and the spaces after it; null
    /// with <paramref name="error"/> saying what is wrong when no type is there.
    /// </summary>
    public static ClaimTypeName? Parse(string text, ref int at, out string? error)
    {
        error = null;
        Spaces(text, ref at);
        if (Identifier(text, ref at) is not { } first)
        {
            error = at < text.Length ? $"'{text[at]}' at column {at + 1} begins no type; write a type name or _" : "a type is missing at the end";
            return null;
        }

        ClaimTypeName type;
        if (first == "_")
        {
            type = Hole;
        }
        else
        {
            var parts = new List<string> { first };
            while (at < text.Length && text[at] == '.')
            {
                at++;
                if (Identifier(text, ref at) is not { } part)
                {
                    error = $"a name is missing after '.' at column {at}";
                    return null;
                }

                parts.Add(part);
            }

            var arguments = new List<ClaimTypeName>();
            Spaces(text, ref at);
            if (at < text.Length && text[at] == '[' && !Ranks(text, at, out _))
            {
                at++;
                do
                {
                    if (Parse(text, ref at, out error) is not { } argument)
                    {
                        return null;
                    }

                    arguments.Add(argument);
                }
                while (Take(text, ref at, ','));

                if (!Take(text, ref at, ']'))
                {
                    error = $"']' is missing at column {at + 1} to close the type arguments";
                    return null;
                }
            }

            type = new Named(parts, arguments);
        }

        while (true)
        {
            Spaces(text, ref at);
            if (at < text.Length && text[at] == '?')
            {
                at++;
                type = new NullableName(type);
            }
            else if (at < text.Length && Ranks(text, at, out var rank))
            {
                at += rank + 2;
                type = new ArrayName(type, rank);
            }
            else
            {
                return type;
            }
        }
    }

    /// <summary>Whether <paramref name="type"/> is a type this name matches: a hole matches any.</summary>
    public abstract bool Matches(ITypeSymbol type);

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
    internal static string? Keyword(SpecialType type) => type switch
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

    /// <summary>A C# identifier, or <c>_</c>, at <paramref name="at"/>; null when none starts there.</summary>
    internal static string? Identifier(string text, ref int at)
    {
        var start = at;
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] == '_') && (at > start || !char.IsDigit(text[at])))
        {
            at++;
        }

        return at > start ? text.Substring(start, at - start) : null;
    }

    /// <summary>Skips the spaces at <paramref name="at"/>.</summary>
    internal static void Spaces(string text, ref int at)
    {
        while (at < text.Length && text[at] == ' ')
        {
            at++;
        }
    }

    /// <summary>Takes <paramref name="symbol"/>, after any spaces; whether it was there.</summary>
    internal static bool Take(string text, ref int at, char symbol)
    {
        Spaces(text, ref at);
        if (at < text.Length && text[at] == symbol)
        {
            at++;
            Spaces(text, ref at);
            return true;
        }

        return false;
    }

    /// <summary>Whether an array's brackets, <c>[]</c> or <c>[,]</c>, start at <paramref name="at"/>, and how many commas they hold.</summary>
    private static bool Ranks(string text, int at, out int commas)
    {
        commas = 0;
        var end = at + 1;
        while (end < text.Length && text[end] == ',')
        {
            end++;
        }

        commas = end - at - 1;
        return text[at] == '[' && end < text.Length && text[end] == ']';
    }

    private sealed record HoleName : ClaimTypeName
    {
        public override bool Matches(ITypeSymbol type) => true;
    }

    /// <summary>A name, its parts as written, and its type arguments: <c>NodaTime.LocalDate</c>, <c>Func[_, int]</c>.</summary>
    private sealed record Named(IReadOnlyList<string> Parts, IReadOnlyList<ClaimTypeName> Arguments) : ClaimTypeName
    {
        public override bool Matches(ITypeSymbol type)
        {
            var name = Parts[Parts.Count - 1];
            if (Parts.Count == 1 && Arguments.Count == 0 && Keyword(type.SpecialType) is { } keyword)
            {
                return keyword == name;
            }

            if (type.Name != name || (type is ITypeParameterSymbol && Parts.Count > 1))
            {
                return false;
            }

            // Each qualifier names the type's container, innermost first: Text.InstantPattern, NodaTime.Text.InstantPattern.
            ISymbol? container = type.ContainingType ?? (ISymbol?)type.ContainingNamespace;
            for (var part = Parts.Count - 2; part >= 0; part--)
            {
                // The global namespace, named "", ends every walk: no part is empty.
                if (container!.Name != Parts[part])
                {
                    return false;
                }

                container = container.ContainingType ?? (ISymbol?)container.ContainingNamespace;
            }

            var arguments = type is INamedTypeSymbol named ? named.TypeArguments : [];
            return arguments.Length == Arguments.Count && Arguments.Zip(arguments, (pattern, argument) => pattern.Matches(argument)).All(same => same);
        }
    }

    /// <summary>An array of <paramref name="Element"/>: <c>int[]</c>, and <c>int[,]</c> for rank 2.</summary>
    private sealed record ArrayName(ClaimTypeName Element, int Commas) : ClaimTypeName
    {
        public override bool Matches(ITypeSymbol type) => type is IArrayTypeSymbol array && array.Rank == Commas + 1 && Element.Matches(array.ElementType);
    }

    /// <summary>A nullable <paramref name="Inner"/>: <c>int?</c> is <c>Nullable[int]</c>; <c>string?</c> is a string.</summary>
    private sealed record NullableName(ClaimTypeName Inner) : ClaimTypeName
    {
        public override bool Matches(ITypeSymbol type) =>
            type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
                ? Inner.Matches(((INamedTypeSymbol)type).TypeArguments[0])
                : type.IsReferenceType && Inner.Matches(type);
    }
}
