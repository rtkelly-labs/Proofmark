namespace Proofmark.Claims.Headers;

/// <summary>
/// A type as a claim writes it, in square-bracket type-argument grammar, with <c>_</c> for a type to infer:
/// <code>
/// int, string, decimal          C#'s keyword for a .NET type
/// LocalDate, NodaTime.LocalDate a name, qualified as far as it needs to be
/// IEnumerable[int], Func[_, _]  type arguments in square brackets; _ is a hole, any type
/// int[], int[,]                 an array, of any rank
/// int?                          a nullable value type, or a reference type
/// </code>
/// Read from a <c>.claims</c> header's holes; <see cref="ToString"/> writes it back as it reads.
/// </summary>
public abstract record ClaimTypeName
{
    private protected ClaimTypeName()
    {
    }

    /// <summary>The hole, <c>_</c>: any type.</summary>
    public static ClaimTypeName Hole { get; } = new HoleTypeName();

    /// <summary>Reads <paramref name="text"/> as one type; null with <paramref name="error"/> saying what is wrong.</summary>
    /// <param name="text">The type, such as <c>Func[_, int]</c>.</param>
    /// <param name="error">Why it is no type; null when it is one.</param>
    /// <returns>The type, or null.</returns>
    public static ClaimTypeName? Parse(string text, out string? error)
    {
        ArgumentNullException.ThrowIfNull(text);
        var at = 0;
        if (Parse(text, ref at, out error) is not { } type)
        {
            return null;
        }

        if (at < text.Length)
        {
            error = $"'{text.Substring(at)}' follows the type";
            return null;
        }

        return type;
    }

    /// <summary>The type as a claim writes it: <c>Func[_, int]</c>, <c>int[,]</c>, <c>long?</c>.</summary>
    /// <returns>The type's text, which <see cref="Parse(string, out string?)"/> reads back as this type.</returns>
    public abstract override string ToString();

    /// <summary>
    /// Reads a type from <paramref name="text"/> at <paramref name="at"/>, moving past it and the spaces after it; null
    /// with <paramref name="error"/> saying what is wrong when no type is there.
    /// </summary>
    internal static ClaimTypeName? Parse(string text, ref int at, out string? error)
    {
        error = null;
        HeaderText.Spaces(text, ref at);
        if (HeaderText.Identifier(text, ref at) is not { } first)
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
            if (Parts(text, first, ref at, out error) is not { } parts)
            {
                return null;
            }

            ClaimTypeName[] arguments = [];
            HeaderText.Spaces(text, ref at);
            if (at < text.Length && text[at] == '[' && !Ranks(text, at, out _))
            {
                at++;
                if (TypeArguments(text, ref at, out error) is not { } parsed)
                {
                    return null;
                }

                arguments = parsed;
                if (!HeaderText.Take(text, ref at, ']'))
                {
                    error = $"']' is missing at column {at + 1} to close the type arguments";
                    return null;
                }
            }

            type = new NamedTypeName(parts, arguments);
        }

        while (true)
        {
            HeaderText.Spaces(text, ref at);
            if (at < text.Length && text[at] == '?')
            {
                at++;
                type = new NullableTypeName(type);
            }
            else if (at < text.Length && Ranks(text, at, out var commas))
            {
                at += commas + 2;
                type = new ArrayTypeName(type, commas + 1);
            }
            else
            {
                return type;
            }
        }
    }

    /// <summary>The dotted parts of a name, starting with <paramref name="first"/>, up to the next type argument or suffix.</summary>
    private static IReadOnlyList<string>? Parts(string text, string first, ref int at, out string? error)
    {
        error = null;
        if (at >= text.Length || text[at] != '.')
        {
            return [first];
        }

        at++;
        if (HeaderText.Identifier(text, ref at) is not { } part)
        {
            error = $"a name is missing after '.' at column {at}";
            return null;
        }

        if (Parts(text, part, ref at, out error) is not { } rest)
        {
            return null;
        }

        return [first, .. rest];
    }

    /// <summary>The type arguments after <c>[</c>, separated by commas, up to the closing bracket; null on the first fault.</summary>
    private static ClaimTypeName[]? TypeArguments(string text, ref int at, out string? error)
    {
        if (Parse(text, ref at, out error) is not { } argument)
        {
            return null;
        }

        if (!HeaderText.Take(text, ref at, ','))
        {
            return [argument];
        }

        return TypeArguments(text, ref at, out error) is { } rest ? [argument, .. rest] : null;
    }

    /// <summary>Whether an array's brackets, <c>[]</c> or <c>[,]</c>, start at <paramref name="at"/>, and how many commas they hold.</summary>
    private static bool Ranks(string text, int at, out int commas)
    {
        var end = at + 1;
        while (end < text.Length && text[end] == ',')
        {
            end++;
        }

        commas = end - at - 1;
        return text[at] == '[' && end < text.Length && text[end] == ']';
    }
}

/// <summary>The hole, <c>_</c>: any type.</summary>
internal sealed record HoleTypeName : ClaimTypeName
{
    internal HoleTypeName()
    {
    }

    /// <inheritdoc/>
    public override string ToString() => "_";
}

/// <summary>A name, its parts as written, and its type arguments: <c>NodaTime.LocalDate</c>, <c>Func[_, int]</c>.</summary>
/// <param name="Parts">The dotted parts of the name, the type's own last.</param>
/// <param name="Arguments">Its type arguments, holes included; none for a type that writes none.</param>
internal sealed record NamedTypeName(IReadOnlyList<string> Parts, IReadOnlyList<ClaimTypeName> Arguments) : ClaimTypeName
{
    /// <inheritdoc/>
    public override string ToString() =>
        string.Join(".", Parts) + (Arguments.Count > 0 ? "[" + string.Join(", ", Arguments) + "]" : "");
}

/// <summary>An array of <paramref name="Element"/>: <c>int[]</c>, and <c>int[,]</c> for rank 2.</summary>
/// <param name="Element">The type of its items.</param>
/// <param name="Rank">How many dimensions it has.</param>
internal sealed record ArrayTypeName(ClaimTypeName Element, int Rank) : ClaimTypeName
{
    /// <inheritdoc/>
    public override string ToString() => $"{Element}[{new string(',', Rank - 1)}]";
}

/// <summary>A nullable <paramref name="Inner"/>: <c>int?</c> is <c>Nullable[int]</c>; <c>string?</c> is a string.</summary>
/// <param name="Inner">The type made nullable.</param>
internal sealed record NullableTypeName(ClaimTypeName Inner) : ClaimTypeName
{
    /// <inheritdoc/>
    public override string ToString() => $"{Inner}?";
}
