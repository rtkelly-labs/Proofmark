namespace Proofmark.Claims.Headers;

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
public sealed record ClaimsHeader(IReadOnlyList<HeaderSegment> Segments, HeaderOperator? Operator, IReadOnlyList<ClaimTypeName>? Parameters)
{
    /// <summary>The dotted names, each with its type arguments: the type's path, then the member's name.</summary>
    public IReadOnlyList<HeaderSegment> Segments { get; init; } = [.. Segments];

    /// <summary>The parameter types in parentheses, holes included; null when it writes none.</summary>
    public IReadOnlyList<ClaimTypeName>? Parameters { get; init; } = Parameters is null ? null : [.. Parameters];

    // Longest first, so >>> is read before >> and > could be.
    private static readonly string[] Operators =
        [">>>", "==", "!=", "<=", ">=", "++", "--", "<<", ">>", "+", "-", "*", "/", "%", "<", ">", "!", "~", "&", "|", "^"];

    /// <summary>Whether a header is a member's name rather than its documentation ID (<c>M:</c>, <c>P:</c>).</summary>
    /// <param name="header">The header, as its line writes it.</param>
    /// <returns>True for a name such as <c>Calc.Add</c>; false for <c>M:Lib.Calc.Add(System.Int32)</c>.</returns>
    public static bool Names(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return header.Length < 2 || header[1] != ':';
    }

    /// <summary>Reads <paramref name="text"/> as a header; null with <paramref name="error"/> saying what is wrong.</summary>
    /// <param name="text">The header, such as <c>MoreEnumerable.Batch(_, int, _)</c>.</param>
    /// <param name="error">Why it is no member's name; null when it is one.</param>
    /// <returns>The header, or null.</returns>
    public static ClaimsHeader? Parse(string text, out string? error)
    {
        ArgumentNullException.ThrowIfNull(text);
        error = null;
        var at = 0;
        var segments = ParseSegments(text, ref at, first: true, out var op, out error);
        if (segments is null)
        {
            return null;
        }

        ClaimTypeName[]? parameters = null;
        if (HeaderText.Take(text, ref at, '(') && (parameters = HeaderText.Take(text, ref at, ')') ? [] : Types(text, ref at, ')', out error)) is null)
        {
            return null;
        }

        HeaderText.Spaces(text, ref at);
        if (at < text.Length)
        {
            error = $"'{text.Substring(at)}' follows the member; a header ends with its parameters, such as Calc.Add(_, _)";
            return null;
        }

        error = null;
        return new ClaimsHeader(segments, op, parameters);
    }

    /// <summary>The dotted member name segments, or an operator or conversion suffix after the first segment.</summary>
    private static HeaderSegment[]? ParseSegments(string text, ref int at, bool first, out HeaderOperator? op, out string? error)
    {
        op = null;
        error = null;
        var start = at;
        var word = HeaderText.Identifier(text, ref at);
        if (!first && word is "operator" or "implicit" or "explicit")
        {
            op = word == "operator" ? OperatorAfter(text, ref at, out error) : Conversion(text, ref at, word == "implicit", out error);
            return op is null ? null : [];
        }

        if (word is null || word == "_")
        {
            error = start < text.Length ? $"'{text[start]}' at column {start + 1} begins no name; write the type, then the member, such as Calc.Add" : "a name is missing at the end";
            return null;
        }

        ClaimTypeName[]? arguments = null;
        if (HeaderText.Take(text, ref at, '[') && (arguments = Types(text, ref at, ']', out error)) is null)
        {
            return null;
        }

        var head = new HeaderSegment(word, arguments);
        if (!HeaderText.Take(text, ref at, '.'))
        {
            return [head];
        }

        if (ParseSegments(text, ref at, first: false, out op, out error) is not { } tail)
        {
            return null;
        }

        return [head, .. tail];
    }

    /// <summary>Types separated by commas, up to and past <paramref name="close"/>.</summary>
    private static ClaimTypeName[]? Types(string text, ref int at, char close, out string? error)
    {
        if (ClaimTypeName.Parse(text, ref at, out error) is not { } type)
        {
            return null;
        }

        if (!HeaderText.Take(text, ref at, ','))
        {
            if (!HeaderText.Take(text, ref at, close))
            {
                error = $"'{close}' is missing at column {at + 1}";
                return null;
            }

            return [type];
        }

        return Types(text, ref at, close, out error) is { } rest ? [type, .. rest] : null;
    }

    /// <summary>The operator after <c>operator</c>: <c>==</c>, <c>+</c>, or <c>true</c> and <c>false</c>.</summary>
    private static HeaderOperator? OperatorAfter(string text, ref int at, out string? error)
    {
        HeaderText.Spaces(text, ref at);
        var rest = text.Substring(at);
        var token = Operators.FirstOrDefault(candidate => rest.StartsWith(candidate, StringComparison.Ordinal));
        if (token is not null)
        {
            at += token.Length;
        }
        else if (HeaderText.Identifier(text, ref at) is { } truth && truth is "true" or "false")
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
        HeaderText.Spaces(text, ref at);
        if (HeaderText.Identifier(text, ref at) != "operator")
        {
            error = $"'{(implicitly ? "implicit" : "explicit")}' is followed by no operator; write {(implicitly ? "implicit" : "explicit")} operator and the type it converts to, such as implicit operator decimal";
            return null;
        }

        return ClaimTypeName.Parse(text, ref at, out error) is { } result ? new HeaderOperator(implicitly ? "implicit" : "explicit", result) : null;
    }

    /// <summary>The header as a claims file writes it, which <see cref="Parse"/> reads back as this header.</summary>
    /// <returns>Such as <c>IPattern[_].Parse(string)</c> or <c>Money.implicit operator decimal</c>.</returns>
    public override string ToString()
    {
        var path = string.Join(".", Segments);
        var member = Operator is null ? path
            : Operator.Result is { } result ? $"{path}.{Operator.Token} operator {result}"
            : $"{path}.operator {Operator.Token}";
        return member + (Parameters is null ? "" : "(" + string.Join(", ", Parameters) + ")");
    }
}

/// <summary>One dotted name of a header, and the type arguments in square brackets after it, if it writes any.</summary>
/// <param name="Name">The name.</param>
/// <param name="Arguments">Its type arguments, holes included; null when it writes none.</param>
public sealed record HeaderSegment(string Name, IReadOnlyList<ClaimTypeName>? Arguments)
{
    /// <summary>Its type arguments, holes included; null when it writes none.</summary>
    public IReadOnlyList<ClaimTypeName>? Arguments { get; init; } = Arguments is null ? null : [.. Arguments];

    /// <summary>The name and its type arguments: <c>IPattern[_]</c>.</summary>
    /// <returns>The segment as a header writes it.</returns>
    public override string ToString() => Name + (Arguments is null ? "" : "[" + string.Join(", ", Arguments) + "]");
}

/// <summary>The operator a header names: <c>==</c>, or a conversion's <c>implicit</c> or <c>explicit</c> and its result type.</summary>
/// <param name="Token">The operator, or <c>implicit</c> or <c>explicit</c>.</param>
/// <param name="Result">A conversion's result type; null for an operator.</param>
public sealed record HeaderOperator(string Token, ClaimTypeName? Result);
