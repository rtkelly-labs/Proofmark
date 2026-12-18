namespace Proofmark.Generator.DocClaims;

/// <summary>
/// A <c>.claims</c> header that names a member, not its signature: the type that declares it, then the member, with
/// holes (<c>_</c>, any type) to narrow an overloaded name. Each claim under it calls one of the members it names.
/// <code>
/// MoreEnumerable.Batch                     every Batch on MoreEnumerable
/// MoreEnumerable.Batch(_, _)               the two-parameter Batches
/// MoreEnumerable.Batch(_, int, _)          the three-parameter Batches whose second parameter is an int
/// MoreEnumerable.Batch[_, _](_, _)         the two-parameter Batches with two type parameters
/// NodaTime.LocalDate(_, _, _)              LocalDate's three-parameter constructors
/// IPattern[_].Parse                        Parse on the generic IPattern
/// Instant.operator ==(_, _)                an operator, as C# names it
/// Money.implicit operator decimal          a conversion, by its result type
/// Instant.IComparable.CompareTo            an explicit implementation, by its interface
/// </code>
/// </summary>
/// <param name="Segments">The dotted names, each with its type arguments: the type's path, then the member's name.</param>
/// <param name="Operator">The operator or conversion it names; null for a named member or a constructor.</param>
/// <param name="Parameters">The parameter types in parentheses, holes included; null when it writes none.</param>
internal sealed record ClaimsHeader(IReadOnlyList<HeaderSegment> Segments, HeaderOperator? Operator, IReadOnlyList<ClaimTypeName>? Parameters)
{
    // Longest first, so >>> is read before >> and > could be.
    private static readonly string[] Operators =
        [">>>", "==", "!=", "<=", ">=", "++", "--", "<<", ">>", "+", "-", "*", "/", "%", "<", ">", "!", "~", "&", "|", "^"];

    /// <summary>Whether a header is a member's name rather than its documentation ID (<c>M:</c>, <c>P:</c>).</summary>
    public static bool Names(string header) => header.Length < 2 || header[1] != ':';

    /// <summary>Reads <paramref name="text"/> as a header; null with <paramref name="error"/> saying what is wrong.</summary>
    public static ClaimsHeader? Parse(string text, out string? error)
    {
        error = null;
        var at = 0;
        var segments = new List<HeaderSegment>();
        HeaderOperator? op = null;
        do
        {
            var start = at;
            var word = ClaimTypeName.Identifier(text, ref at);
            if (segments.Count > 0 && word is "operator" or "implicit" or "explicit")
            {
                op = word == "operator" ? OperatorAfter(text, ref at, out error) : Conversion(text, ref at, word == "implicit", out error);
                if (op is null)
                {
                    return null;
                }

                break;
            }

            if (word is null || word == "_")
            {
                error = start < text.Length ? $"'{text[start]}' at column {start + 1} begins no name; write the type, then the member, such as Calc.Add" : "a name is missing at the end";
                return null;
            }

            List<ClaimTypeName>? arguments = null;
            if (ClaimTypeName.Take(text, ref at, '['))
            {
                if ((arguments = Types(text, ref at, ']', out error)) is null)
                {
                    return null;
                }
            }

            segments.Add(new HeaderSegment(word, arguments));
        }
        while (ClaimTypeName.Take(text, ref at, '.'));

        List<ClaimTypeName>? parameters = null;
        if (ClaimTypeName.Take(text, ref at, '(') && (parameters = ClaimTypeName.Take(text, ref at, ')') ? [] : Types(text, ref at, ')', out error)) is null)
        {
            return null;
        }

        ClaimTypeName.Spaces(text, ref at);
        if (at < text.Length)
        {
            error = $"'{text.Substring(at)}' follows the member; a header ends with its parameters, such as Calc.Add(_, _)";
            return null;
        }

        error = null;
        return new ClaimsHeader(segments, op, parameters);
    }

    /// <summary>Types separated by commas, up to and past <paramref name="close"/>.</summary>
    private static List<ClaimTypeName>? Types(string text, ref int at, char close, out string? error)
    {
        var types = new List<ClaimTypeName>();
        do
        {
            if (ClaimTypeName.Parse(text, ref at, out error) is not { } type)
            {
                return null;
            }

            types.Add(type);
        }
        while (ClaimTypeName.Take(text, ref at, ','));

        if (!ClaimTypeName.Take(text, ref at, close))
        {
            error = $"'{close}' is missing at column {at + 1}";
            return null;
        }

        return types;
    }

    /// <summary>The operator after <c>operator</c>: <c>==</c>, <c>+</c>, or <c>true</c> and <c>false</c>.</summary>
    private static HeaderOperator? OperatorAfter(string text, ref int at, out string? error)
    {
        ClaimTypeName.Spaces(text, ref at);
        var rest = text.Substring(at);
        var token = Operators.FirstOrDefault(candidate => rest.StartsWith(candidate, StringComparison.Ordinal));
        if (token is not null)
        {
            at += token.Length;
        }
        else if (ClaimTypeName.Identifier(text, ref at) is { } truth && truth is "true" or "false")
        {
            token = truth;
        }
        else
        {
            error = "'operator' is followed by no operator C# lets a type define, such as operator ==";
            return null;
        }

        error = null;
        return new HeaderOperator(token, null);
    }

    /// <summary>The conversion after <c>implicit</c> or <c>explicit</c>: <c>operator decimal</c>, its result type.</summary>
    private static HeaderOperator? Conversion(string text, ref int at, bool implicitly, out string? error)
    {
        ClaimTypeName.Spaces(text, ref at);
        if (ClaimTypeName.Identifier(text, ref at) != "operator")
        {
            error = $"'{(implicitly ? "implicit" : "explicit")}' is followed by no operator; write {(implicitly ? "implicit" : "explicit")} operator and the type it converts to, such as implicit operator decimal";
            return null;
        }

        return ClaimTypeName.Parse(text, ref at, out error) is { } result ? new HeaderOperator(implicitly ? "implicit" : "explicit", result) : null;
    }
}

/// <summary>One dotted name of a header, and the type arguments in square brackets after it, if it writes any.</summary>
/// <param name="Name">The name.</param>
/// <param name="Arguments">Its type arguments, holes included; null when it writes none.</param>
internal sealed record HeaderSegment(string Name, IReadOnlyList<ClaimTypeName>? Arguments);

/// <summary>The operator a header names: <c>==</c>, or a conversion's <c>implicit</c> or <c>explicit</c> and its result type.</summary>
/// <param name="Token">The operator, or <c>implicit</c> or <c>explicit</c>.</param>
/// <param name="Result">A conversion's result type; null for an operator.</param>
internal sealed record HeaderOperator(string Token, ClaimTypeName? Result);
