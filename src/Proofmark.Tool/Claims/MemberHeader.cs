namespace Proofmark.Tool.Claims;

/// <summary>
/// A <c>.claims</c> header that names a member, read as the generator reads it (its <c>ClaimsHeader</c> and
/// <c>ClaimTypeName</c>, parsing only): the type that declares it, then the member, with holes (<c>_</c>) and types to
/// narrow an overloaded name. A mirror until the parser moves to Proofmark.Claims; Optimise's cross-check holds the two
/// to the same answers.
/// <code>
/// MoreEnumerable.Batch[_, _](_, int, _)     segments MoreEnumerable, Batch[_, _]; parameters _, int, _
/// Instant.operator ==(_, _)                 an operator, as C# names it
/// Money.implicit operator decimal           a conversion, by its result type
/// </code>
/// </summary>
/// <param name="Segments">The dotted names, each with its type arguments: the type's path, then the member's name.</param>
/// <param name="Operator">The operator, or <c>implicit</c> or <c>explicit</c>; null for a named member or a constructor.</param>
/// <param name="Parameters">The parameter types in parentheses, holes included; null when it writes none.</param>
/// <param name="Result">A conversion's result type: <c>decimal</c> in <c>implicit operator decimal</c>.</param>
internal sealed record MemberHeader(IReadOnlyList<HeaderSegment> Segments, string? Operator, IReadOnlyList<HeaderType>? Parameters, HeaderType? Result = null)
{
    // Longest first, so >>> is read before >> and > could be.
    internal static readonly string[] Operators =
        [">>>", "==", "!=", "<=", ">=", "++", "--", "<<", ">>", "+", "-", "*", "/", "%", "<", ">", "!", "~", "&", "|", "^"];

    /// <summary>Whether a header is a member's name rather than its documentation ID (<c>M:</c>, <c>P:</c>).</summary>
    public static bool Names(string header) => header.Length < 2 || header[1] != ':';

    /// <summary>Reads <paramref name="text"/> as a header; null with <paramref name="error"/> saying what is wrong.</summary>
    public static MemberHeader? Parse(string text, out string? error)
    {
        error = null;
        var at = 0;
        var segments = new List<HeaderSegment>();
        string? op = null;
        HeaderType? result = null;
        do
        {
            var start = at;
            var word = HeaderType.Identifier(text, ref at);
            if (segments.Count > 0 && word is "operator" or "implicit" or "explicit")
            {
                var (found, converted) = word == "operator" ? (OperatorAfter(text, ref at, out error), null) : Conversion(text, ref at, word, out error);
                if (found is null)
                {
                    return null;
                }

                (op, result) = (found, converted);
                break;
            }

            if (word is null or "_")
            {
                error = start < text.Length ? $"'{text[start]}' at column {start + 1} begins no name; write the type, then the member, such as Calc.Add" : "a name is missing at the end";
                return null;
            }

            List<HeaderType>? arguments = null;
            if (HeaderType.Take(text, ref at, '[') && (arguments = Types(text, ref at, ']', out error)) is null)
            {
                return null;
            }

            segments.Add(new HeaderSegment(word, arguments));
        }
        while (HeaderType.Take(text, ref at, '.'));

        List<HeaderType>? parameters = null;
        if (HeaderType.Take(text, ref at, '(') && (parameters = HeaderType.Take(text, ref at, ')') ? [] : Types(text, ref at, ')', out error)) is null)
        {
            return null;
        }

        HeaderType.Spaces(text, ref at);
        if (at < text.Length)
        {
            error = $"'{text[at..]}' follows the member; a header ends with its parameters, such as Calc.Add(_, _)";
            return null;
        }

        return new MemberHeader(segments, op, parameters, result);
    }

    /// <summary>The header as a claims file writes it: <c>Lib.Box[_].Get[_, _](_, int)</c>, <c>Instant.operator ==(_, _)</c>,
    /// <c>Money.implicit operator decimal</c>.</summary>
    public override string ToString() =>
        $"{string.Join('.', Segments.Select(static segment => segment.Name + HeaderType.List(segment.Arguments, '[', ']')))}{(Result is not null ? $".{Operator} operator {Result}" : Operator is { } op ? $".operator {op}" : "")}{HeaderType.List(Parameters, '(', ')')}";

    /// <summary>Types separated by commas, up to and past <paramref name="close"/>.</summary>
    private static List<HeaderType>? Types(string text, ref int at, char close, out string? error)
    {
        var types = new List<HeaderType>();
        do
        {
            if (HeaderType.Parse(text, ref at, out error) is not { } type)
            {
                return null;
            }

            types.Add(type);
        }
        while (HeaderType.Take(text, ref at, ','));

        error = HeaderType.Take(text, ref at, close) ? null : $"'{close}' is missing at column {at + 1}";
        return error is null ? types : null;
    }

    /// <summary>The operator after <c>operator</c>: <c>==</c>, <c>+</c>, or <c>true</c> and <c>false</c>.</summary>
    private static string? OperatorAfter(string text, ref int at, out string? error)
    {
        HeaderType.Spaces(text, ref at);
        var rest = text[at..];
        var token = Operators.FirstOrDefault(candidate => rest.StartsWith(candidate, StringComparison.Ordinal));
        if (token is not null)
        {
            at += token.Length;
        }
        else if (HeaderType.Identifier(text, ref at) is { } truth && truth is "true" or "false")
        {
            token = truth;
        }

        error = token is null ? "'operator' is followed by no operator C# lets a type define, such as operator ==" : null;
        return token;
    }

    /// <summary>The conversion after <c>implicit</c> or <c>explicit</c>: <c>operator decimal</c>, its result type.</summary>
    private static (string? Word, HeaderType? Result) Conversion(string text, ref int at, string word, out string? error)
    {
        HeaderType.Spaces(text, ref at);
        if (HeaderType.Identifier(text, ref at) != "operator")
        {
            error = $"'{word}' is followed by no operator; write {word} operator and the type it converts to, such as {word} operator decimal";
            return (null, null);
        }

        var result = HeaderType.Parse(text, ref at, out error);
        return (result is null ? null : word, result);
    }
}

/// <summary>One dotted name of a header, and the type arguments in square brackets after it, if it writes any.</summary>
/// <param name="Name">The name.</param>
/// <param name="Arguments">Its type arguments, holes included; null when it writes none.</param>
internal sealed record HeaderSegment(string Name, IReadOnlyList<HeaderType>? Arguments);

/// <summary>
/// A type as a header writes it, in square-bracket type-argument grammar, with <c>_</c> for any type: <c>int</c>,
/// <c>NodaTime.LocalDate</c>, <c>Func[_, int]</c>, <c>int[,]</c>, <c>int?</c>.
/// </summary>
/// <param name="Parts">The dotted name's parts; <c>_</c> alone for a hole.</param>
/// <param name="Arguments">Its type arguments.</param>
/// <param name="Suffix">What follows it: <c>?</c> and array ranks, in order.</param>
internal sealed record HeaderType(IReadOnlyList<string> Parts, IReadOnlyList<HeaderType> Arguments, string Suffix)
{
    /// <summary>Whether this is the hole, <c>_</c>: any type.</summary>
    public bool IsHole => Parts is ["_"];

    /// <summary>The names this type writes: one for itself (a hole too), and those of its type arguments.</summary>
    public int Atoms => 1 + Arguments.Sum(static argument => argument.Atoms);

    /// <summary>How specific it is: a hole 1, a name 2, with its type arguments'. A header that writes less is read more
    /// widely.</summary>
    public int Specificity => (IsHole ? 1 : 2) + Arguments.Sum(static argument => argument.Specificity);

    /// <summary>How deep its type arguments nest: 0 for <c>int</c>, 1 for <c>List[int]</c>.</summary>
    public int Depth => Arguments.Select(static argument => 1 + argument.Depth).DefaultIfEmpty(0).Max();

    /// <summary>The type as a header writes it: <c>Func[_, int]?</c>.</summary>
    public override string ToString() => $"{string.Join('.', Parts)}{(Arguments.Count > 0 ? List(Arguments, '[', ']') : "")}{Suffix}";

    /// <summary>Types between <paramref name="open"/> and <paramref name="close"/>, or nothing when there is no list.</summary>
    internal static string List(IReadOnlyList<HeaderType>? types, char open, char close) =>
        types is null ? "" : $"{open}{string.Join(", ", types)}{close}";

    /// <summary>
    /// Reads a type from <paramref name="text"/> at <paramref name="at"/>, moving past it and the spaces after it; null
    /// with <paramref name="error"/> saying what is wrong when no type is there.
    /// </summary>
    public static HeaderType? Parse(string text, ref int at, out string? error)
    {
        error = null;
        Spaces(text, ref at);
        if (Identifier(text, ref at) is not { } first)
        {
            error = at < text.Length ? $"'{text[at]}' at column {at + 1} begins no type; write a type name or _" : "a type is missing at the end";
            return null;
        }

        var parts = new List<string> { first };
        var arguments = new List<HeaderType>();
        if (first != "_")
        {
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
        }

        var suffix = "";
        while (true)
        {
            Spaces(text, ref at);
            if (at < text.Length && text[at] == '?')
            {
                at++;
                suffix += "?";
            }
            else if (at < text.Length && Ranks(text, at, out var rank))
            {
                at += rank + 2;
                suffix += $"[{new string(',', rank)}]";
            }
            else
            {
                return new HeaderType(parts, arguments, suffix);
            }
        }
    }

    /// <summary>A C# identifier, or <c>_</c>, at <paramref name="at"/>; null when none starts there.</summary>
    internal static string? Identifier(string text, ref int at)
    {
        var start = at;
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] == '_') && (at > start || !char.IsDigit(text[at])))
        {
            at++;
        }

        return at > start ? text[start..at] : null;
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
        var end = at + 1;
        while (end < text.Length && text[end] == ',')
        {
            end++;
        }

        commas = end - at - 1;
        return text[at] == '[' && end < text.Length && text[end] == ']';
    }
}
