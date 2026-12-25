namespace Proofmark.Backends.Protocol;

/// <summary>
/// A type as a backend writes it, in one spelling for every language:
/// <c>int uint double bool string bytes null timestamp duration dyn</c>, <c>list(T)</c>, <c>map(K, V)</c>,
/// <c>function(A, B) -> R</c>, or an object type's own name; a trailing <c>?</c> also takes <c>null</c>.
/// </summary>
/// <param name="Name">The type's name.</param>
/// <param name="Arguments">Its type arguments; a function's parameter types.</param>
/// <param name="Result">A function's result type; null for any other type.</param>
/// <param name="Nullable">Whether <c>null</c> is one of its values.</param>
/// <param name="Open">Whether it is a <c>list</c>, <c>map</c> or <c>function</c> written without its arguments, which takes any.</param>
internal sealed record HostType(string Name, IReadOnlyList<HostType> Arguments, HostType? Result, bool Nullable, bool Open)
{
    /// <summary>The type nothing is known of, which takes any value.</summary>
    public static HostType Dyn { get; } = new("dyn", [], null, true, false);

    /// <summary>Whether CEL can hold every value of the type, so an outcome can be typed against it.</summary>
    public bool IsScalar => Name is "int" or "uint" or "double" or "bool" or "string" or "bytes" or "timestamp" or "duration";

    /// <summary>Reads a type; null when <paramref name="text"/> is none.</summary>
    public static HostType? Parse(string text)
    {
        var at = 0;
        return Read(text, ref at, 0) is { } type && Rest(text, at) == text.Length ? type : null;
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        var arguments = Arguments.Count == 0 && Name != "function" ? "" : $"({string.Join(", ", Arguments)})";
        return $"{Name}{(Open ? "" : arguments)}{(Result is null ? "" : $" -> {Result}")}{(Nullable && Name is not ("dyn" or "null") ? "?" : "")}";
    }

    private static HostType? Read(string text, ref int at, int depth)
    {
        at = Rest(text, at);
        var start = at;
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '_' or '.'))
        {
            at++;
        }

        // Deeper than any signature: a type that nests further is a backend gone wrong.
        if (at == start || depth > 32)
        {
            return null;
        }

        var name = text[start..at];
        var arguments = new List<HostType>();
        var generic = name is "list" or "map" or "function";
        var open = generic;
        if (generic && at < text.Length && text[at] == '(')
        {
            open = false;
            at++;
            while (Rest(text, at) is var next && next < text.Length && text[next] != ')')
            {
                if (Read(text, ref at, depth + 1) is not { } argument)
                {
                    return null;
                }

                arguments.Add(argument);
                at = Rest(text, at);
                if (at < text.Length && text[at] == ',')
                {
                    at++;
                }
            }

            at = Rest(text, at) + 1;
            if (at > text.Length || (name == "list" && arguments.Count != 1) || (name == "map" && arguments.Count != 2))
            {
                return null;
            }
        }

        HostType? result = null;
        if (name == "function" && Rest(text, at) is var arrow && string.CompareOrdinal(text, arrow, "->", 0, 2) == 0)
        {
            at = arrow + 2;
            if ((result = Read(text, ref at, depth + 1)) is null)
            {
                return null;
            }
        }

        var nullable = at < text.Length && text[at] == '?';
        at += nullable ? 1 : 0;
        return new HostType(name, arguments, result, nullable || name is "dyn" or "null", open);
    }

    private static int Rest(string text, int at)
    {
        while (at < text.Length && text[at] == ' ')
        {
            at++;
        }

        return at;
    }
}

/// <summary>One parameter of a member.</summary>
/// <param name="Name">Its name, which a claim's labelled input or argument may use.</param>
/// <param name="Type">Its type; for a variadic parameter, the type of each value it takes.</param>
/// <param name="Optional">Whether a call may leave it out.</param>
/// <param name="Variadic">Whether it takes every further positional argument; only a last parameter does.</param>
/// <param name="Named">Whether only a label fills it, as a keyword-only parameter is in Python and Ruby.</param>
internal sealed record HostParameter(string Name, HostType Type, bool Optional, bool Variadic, bool Named)
{
    /// <summary>The type as its language writes it, the best first: <c>long</c>, which is an <c>int</c> here as Java's
    /// <c>int</c> is. None when the backend doesn't say.</summary>
    public IReadOnlyList<string> Spelled { get; init; } = [];

    /// <summary>The parameter as a message shows it: <c>a: long</c>, <c>sep?: string</c>, <c>...xs: int</c>.</summary>
    public override string ToString() => $"{(Variadic ? "..." : "")}{Name}{(Optional ? "?" : "")}: {Shown}";

    /// <summary>The type as a message names it: as its language does, when the backend says.</summary>
    public string Shown => Spelled.FirstOrDefault(static type => type.Length > 0) ?? Type.ToString();
}

/// <summary>One overload of a member; a method's receiver is its first parameter.</summary>
internal sealed record HostSignature(IReadOnlyList<HostParameter> Parameters, HostType Result)
{
    /// <summary>Whether it is what runs for the member's overloads and is none itself, as in TypeScript and Python: a
    /// comment on it is about them all.</summary>
    public bool Implementation { get; init; }

    /// <summary>The parameters its declaration lists: all but the receiver, which every backend names <c>this</c> or
    /// <c>self</c>.</summary>
    public IReadOnlyList<HostParameter> Declared => Parameters.Count > 0 && Parameters[0].Name is "this" or "self" ? [.. Parameters.Skip(1)] : Parameters;
}

/// <summary>A member a backend found: a function, a method, a constructor or a property, and its overloads.</summary>
internal sealed record HostMember(string Name, IReadOnlyList<HostSignature> Overloads);
