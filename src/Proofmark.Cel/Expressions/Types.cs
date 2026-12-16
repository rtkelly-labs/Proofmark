namespace Proofmark.Expressions;

/// <summary>How types fit, join and bind, for the checker.</summary>
internal static class Types
{
    /// <summary>Whether two types could hold the same values: equal, or equal once <c>dyn</c> stands for anything.</summary>
    public static bool Compatible(ExprType left, ExprType right)
    {
        if (left.Kind is TypeKind.Dyn or TypeKind.Error || right.Kind is TypeKind.Dyn or TypeKind.Error)
        {
            return true;
        }

        return left.Kind == right.Kind && left.Arguments.Count == right.Arguments.Count
            && left.Arguments.Zip(right.Arguments, Compatible).All(static fits => fits);
    }

    /// <summary>The type both fit: the more specific where one is <c>dyn</c>, otherwise <c>dyn</c> when they differ.</summary>
    /// <summary>
    /// The one type for a literal's elements: <c>[1, 2] ──▶ list(int)</c>, <c>[1, 'a', 2] ──▶ list(dyn)</c>. Unlike
    /// a fold over <see cref="Join"/>, a conflict stays <c>dyn</c> rather than taking the next element's type.
    /// </summary>
    public static ExprType JoinAll(IEnumerable<ExprType> types)
    {
        var joined = ExprType.Dyn;
        foreach (var type in types)
        {
            var next = Join(joined, type);
            if (next.Kind == TypeKind.Dyn && joined.Kind != TypeKind.Dyn && type.Kind != TypeKind.Dyn)
            {
                return ExprType.Dyn;
            }

            joined = next;
        }

        return joined;
    }

    public static ExprType Join(ExprType left, ExprType right)
    {
        if (left.Kind == TypeKind.Error || right.Kind == TypeKind.Error)
        {
            return ExprType.Error;
        }

        if (left.Kind == TypeKind.Dyn)
        {
            return right;
        }

        if (right.Kind == TypeKind.Dyn || left.Equals(right))
        {
            return left;
        }

        return (left.Kind, right.Kind) switch
        {
            (TypeKind.List, TypeKind.List) => ExprType.ListOf(Join(left.Arguments[0], right.Arguments[0])),
            (TypeKind.Map, TypeKind.Map) => ExprType.MapOf(Join(left.Arguments[0], right.Arguments[0]), Join(left.Arguments[1], right.Arguments[1])),
            _ => ExprType.Dyn,
        };
    }

    /// <summary>Whether a value of one type fits a parameter of another, binding type parameters as it goes.</summary>
    public static bool Fits(ExprType actual, ExprType expected, Dictionary<string, ExprType> bindings)
    {
        if (expected.Kind == TypeKind.Parameter)
        {
            if (!bindings.TryGetValue(expected.Name, out var bound))
            {
                bindings[expected.Name] = actual;
                return true;
            }

            if (!Compatible(actual, bound))
            {
                return false;
            }

            bindings[expected.Name] = Join(bound, actual);
            return true;
        }

        if (actual.Kind is TypeKind.Dyn or TypeKind.Error || expected.Kind == TypeKind.Dyn)
        {
            return true;
        }

        return actual.Kind == expected.Kind && actual.Arguments.Count == expected.Arguments.Count
            && actual.Arguments.Zip(expected.Arguments, (a, e) => Fits(a, e, bindings)).All(static fits => fits);
    }

    /// <summary>A type with its parameters replaced by what they were bound to (<c>dyn</c> when unbound).</summary>
    /// <remarks>With <paramref name="keepUnbound"/>, an unbound parameter stays a parameter, so a lambda can still bind it.</remarks>
    public static ExprType Substitute(ExprType type, Dictionary<string, ExprType> bindings, bool keepUnbound = false) => type.Kind switch
    {
        TypeKind.Parameter => bindings.TryGetValue(type.Name, out var bound) ? bound : keepUnbound ? type : ExprType.Dyn,
        TypeKind.List => ExprType.ListOf(Substitute(type.Arguments[0], bindings, keepUnbound)),
        TypeKind.Map => ExprType.MapOf(Substitute(type.Arguments[0], bindings, keepUnbound), Substitute(type.Arguments[1], bindings, keepUnbound)),
        TypeKind.Function => ExprType.FunctionOf(
            Substitute(type.Arguments[type.Arguments.Count - 1], bindings, keepUnbound),
            [.. type.Arguments.Take(type.Arguments.Count - 1).Select(a => Substitute(a, bindings, keepUnbound))]),
        _ => type,
    };
}

/// <summary>The built-in functions and operators, as overloads.</summary>
internal static class Builtins
{
    private static readonly ExprType A = ExprType.ParameterOf("A");
    private static readonly ExprType K = ExprType.ParameterOf("K");
    private static readonly ExprType V = ExprType.ParameterOf("V");
    private static readonly ExprType ListA = ExprType.ListOf(A);
    private static readonly ExprType MapKv = ExprType.MapOf(K, V);
    private static readonly ExprType[] Numbers = [ExprType.Int, ExprType.Uint, ExprType.Double];

    private static readonly Dictionary<string, FunctionOverload[]> Table = Build();

    public static IReadOnlyList<FunctionOverload> Of(string name) => Table.TryGetValue(name, out var overloads) ? overloads : [];

    private static Dictionary<string, FunctionOverload[]> Build()
    {
        var ordered = new[] { ExprType.String, ExprType.Bytes, ExprType.Bool }.Concat(Numbers).ToArray();
        var ordering = ordered.Select(t => (t, t)).Concat(
            from l in Numbers from r in Numbers where !l.Equals(r) select (l, r)).ToArray();
        var table = new Dictionary<string, FunctionOverload[]>(StringComparer.Ordinal)
        {
            [Operators.Add] = [.. Numbers.Concat([ExprType.String, ExprType.Bytes, ListA]).Select(t => Global(Operators.Add, t, t, t))],
            [Operators.Subtract] = Arithmetic(Operators.Subtract, Numbers),
            [Operators.Multiply] = Arithmetic(Operators.Multiply, Numbers),
            [Operators.Divide] = Arithmetic(Operators.Divide, Numbers),
            [Operators.Remainder] = Arithmetic(Operators.Remainder, [ExprType.Int, ExprType.Uint]),
            [Operators.Negate] = [Global(Operators.Negate, ExprType.Int, ExprType.Int), Global(Operators.Negate, ExprType.Double, ExprType.Double)],
            [Operators.Index] = [Global(Operators.Index, A, ListA, ExprType.Int), Global(Operators.Index, A, ListA, ExprType.Uint), Global(Operators.Index, V, MapKv, K)],
            [Operators.In] = [Global(Operators.In, ExprType.Bool, A, ListA), Global(Operators.In, ExprType.Bool, K, MapKv)],
            ["size"] = [.. new[] { ExprType.String, ExprType.Bytes, ListA, MapKv }.SelectMany(t => new[] { Global("size", ExprType.Int, t), Receiver("size", t, ExprType.Int) })],
            ["contains"] = [Receiver("contains", ExprType.String, ExprType.Bool, ExprType.String)],
            ["startsWith"] = [Receiver("startsWith", ExprType.String, ExprType.Bool, ExprType.String)],
            ["endsWith"] = [Receiver("endsWith", ExprType.String, ExprType.Bool, ExprType.String)],
            ["matches"] = [Receiver("matches", ExprType.String, ExprType.Bool, ExprType.String), Global("matches", ExprType.Bool, ExprType.String, ExprType.String)],
            ["int"] = Conversion("int", ExprType.Int, [.. Numbers, ExprType.String]),
            ["uint"] = Conversion("uint", ExprType.Uint, [.. Numbers, ExprType.String]),
            ["double"] = Conversion("double", ExprType.Double, [.. Numbers, ExprType.String]),
            ["string"] = Conversion("string", ExprType.String, [.. Numbers, ExprType.String, ExprType.Bytes, ExprType.Bool]),
            ["bytes"] = Conversion("bytes", ExprType.Bytes, [ExprType.String, ExprType.Bytes]),
            ["bool"] = Conversion("bool", ExprType.Bool, [ExprType.Bool, ExprType.String]),
        };
        foreach (var op in new[] { Operators.Less, Operators.LessOrEqual, Operators.Greater, Operators.GreaterOrEqual })
        {
            table[op] = [.. ordering.Select(p => Global(op, ExprType.Bool, p.Item1, p.Item2))];
        }

        return table;
    }

    private static FunctionOverload[] Arithmetic(string name, ExprType[] types) => [.. types.Select(t => Global(name, t, t, t))];

    private static FunctionOverload[] Conversion(string name, ExprType result, ExprType[] from) => [.. from.Select(t => Global(name, result, t))];

    private static FunctionOverload Global(string name, ExprType result, params ExprType[] parameters) => new(name, null, parameters, result);

    private static FunctionOverload Receiver(string name, ExprType receiver, ExprType result, params ExprType[] parameters) => new(name, receiver, parameters, result);
}
