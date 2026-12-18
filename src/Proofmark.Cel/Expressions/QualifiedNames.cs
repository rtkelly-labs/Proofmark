namespace Proofmark.Expressions;

/// <summary>
/// Names as CEL resolves them in a container (a dotted namespace such as <c>com.example</c>). In container
/// <c>a.b</c> the name <c>x</c> is tried as <c>a.b.x</c>, then <c>a.x</c>, then <c>x</c>; a name that starts with
/// <c>.</c> is tried only from the root. A dotted selection <c>x.y.z</c> is the variable <c>x.y.z</c> when one is
/// declared, otherwise field <c>z</c> of <c>x.y</c>, and so on: the longest declared prefix wins. A local variable (a
/// macro's) named as the first part shadows every dotted and contained name, unless the name starts with <c>.</c>.
/// </summary>
internal static class QualifiedNames
{
    /// <summary>The dotted name a selection spells, <c>a.b.c</c>, given its first part from <see cref="Root"/>.</summary>
    public static string Of(SelectExpr select, string root)
    {
        var length = root.Length;
        for (Expr part = select; part is SelectExpr s; part = s.Operand)
        {
            length += s.Field.Length + 1;
        }

        var name = new char[length];
        var at = length;
        for (Expr part = select; part is SelectExpr s; part = s.Operand)
        {
            at -= s.Field.Length;
            s.Field.CopyTo(0, name, at, s.Field.Length);
            name[--at] = '.';
        }

        root.CopyTo(0, name, 0, root.Length);
        return new string(name);
    }

    /// <summary>
    /// The first part of the dotted name a selection spells, without spelling it; <c>null</c> when it isn't a chain of
    /// plain names (a presence test, a backticked field, which is only ever a field, or a selection from a call or a literal).
    /// </summary>
    public static string? Root(SelectExpr select)
    {
        Expr part = select;
        while (part is SelectExpr s)
        {
            if (s.IsTest || !Lexer.IsPlainName(s.Field))
            {
                return null;
            }

            part = s.Operand;
        }

        return (part as IdentifierExpr)?.Name;
    }

    /// <summary>Whether any of the names is dotted, so a selection could spell it.</summary>
    public static bool AnyDotted(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (name.IndexOf(".", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a name starts with <c>.</c>, and so is resolved only from the root.</summary>
    public static bool Rooted(string name) => name.StartsWith(".", StringComparison.Ordinal);

    /// <summary>
    /// The first of a name's candidates in a container that <paramref name="resolve"/> finds, most qualified first; a
    /// rooted name is tried once, without its dot.
    /// </summary>
    public static T? Resolve<T>(string name, string container, Func<string, T?> resolve)
        where T : class
    {
        if (Rooted(name))
        {
            return resolve(name.Substring(1));
        }

        for (var scope = container; scope.Length > 0; scope = Parent(scope))
        {
            if (resolve(scope + "." + name) is { } found)
            {
                return found;
            }
        }

        return resolve(name);
    }

    private static string Parent(string scope)
    {
        var dot = scope.LastIndexOf(".", StringComparison.Ordinal);
        return dot < 0 ? string.Empty : scope.Substring(0, dot);
    }
}
