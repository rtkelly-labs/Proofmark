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

        // Any two type values may be compared: type(x) == int is well typed whatever x is.
        return left.Kind == right.Kind && (left.Kind == TypeKind.Type || (left.Arguments.Count == right.Arguments.Count && All(left.Arguments, right.Arguments, null)));
    }

    // Pairwise Compatible, or Fits when there are bindings, stopping at the first pair that fails: the checker runs
    // this for every overload it tries, so it is a loop rather than a Zip with a closure.
    private static bool All(IReadOnlyList<ExprType> left, IReadOnlyList<ExprType> right, Dictionary<string, ExprType>? bindings)
    {
        for (var i = 0; i < left.Count; i++)
        {
            if (!(bindings is null ? Compatible(left[i], right[i]) : Fits(left[i], right[i], bindings)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The one type for a literal's elements: <c>[1, 2] ──▶ list(int)</c>, <c>[1, 'a'] ──▶ list(dyn)</c>,
    /// <c>[[1], ['a'], [2]] ──▶ list(list(dyn))</c>, and <c>[] ──▶ list(dyn)</c>. See <see cref="Unify"/>.
    /// </summary>
    public static ExprType JoinAll(IEnumerable<ExprType> types)
    {
        ExprType? joined = null;
        foreach (var type in types)
        {
            joined = joined is null ? type : Unify(joined, type);
        }

        return joined ?? ExprType.Dyn;
    }

    /// <summary>
    /// The type two values may both have, where <c>dyn</c> means any type: a disagreement at any depth becomes
    /// <c>dyn</c> there, and <c>dyn</c> stays <c>dyn</c>. <c>int ⊔ dyn ──▶ dyn</c>,
    /// <c>list(int) ⊔ list(string) ──▶ list(dyn)</c>. Unlike <see cref="Join"/>, it is associative, so the order of
    /// a literal's elements can't change its type.
    /// </summary>
    public static ExprType Unify(ExprType left, ExprType right)
    {
        if (left.Kind == TypeKind.Error || right.Kind == TypeKind.Error)
        {
            return ExprType.Error;
        }

        // An open type takes whatever it meets; equal types are themselves.
        if (left.Equals(right) || right.Equals(ExprType.Open))
        {
            return left;
        }

        return (left.Kind, right.Kind) switch
        {
            _ when left.Equals(ExprType.Open) => right,
            (TypeKind.List, TypeKind.List) => ExprType.ListOf(Unify(left.Arguments[0], right.Arguments[0])),
            (TypeKind.Map, TypeKind.Map) => ExprType.MapOf(Unify(left.Arguments[0], right.Arguments[0]), Unify(left.Arguments[1], right.Arguments[1])),
            (TypeKind.Type, TypeKind.Type) => ExprType.TypeOf(Unify(left.Arguments[0], right.Arguments[0])),
            (TypeKind.Optional, TypeKind.Optional) => ExprType.OptionalOf(Unify(left.Arguments[0], right.Arguments[0])),

            // null may stand for an optional, as CEL lets it stand for any abstract type: [optional.of(1), null] is a list of optionals.
            (TypeKind.Optional, TypeKind.Null) => left,
            (TypeKind.Null, TypeKind.Optional) => right,
            _ => ExprType.Dyn,
        };
    }

    /// <summary>The type both fit: the more specific where one is <c>dyn</c>, otherwise <c>dyn</c> when they differ.</summary>
    public static ExprType Join(ExprType left, ExprType right) => (left.Kind, right.Kind) switch
    {
        (TypeKind.Error, _) or (_, TypeKind.Error) => ExprType.Error,
        _ when right.Equals(ExprType.Open) => left,
        (TypeKind.Dyn, _) => right,
        (_, TypeKind.Dyn) => left,
        (TypeKind.List, TypeKind.List) => ExprType.ListOf(Join(left.Arguments[0], right.Arguments[0])),
        (TypeKind.Map, TypeKind.Map) => ExprType.MapOf(Join(left.Arguments[0], right.Arguments[0]), Join(left.Arguments[1], right.Arguments[1])),
        (TypeKind.Type, TypeKind.Type) => ExprType.TypeOf(Join(left.Arguments[0], right.Arguments[0])),
        (TypeKind.Optional, TypeKind.Optional) => ExprType.OptionalOf(Join(left.Arguments[0], right.Arguments[0])),
        _ => left.Equals(right) ? left : ExprType.Dyn,
    };

    /// <summary>
    /// Whether a value of one type fits a parameter of another, binding type parameters as it goes. A parameter met as
    /// two types binds to their <see cref="Unify"/>, as CEL binds it: <c>int</c> and <c>dyn</c> make <c>dyn</c>. A
    /// <c>dyn</c> value binds every parameter it stands for to <c>dyn</c>: <c>dyn(x).orValue(1)</c> is <c>dyn</c>.
    /// </summary>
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

            bindings[expected.Name] = Unify(bound, actual);
            return true;
        }

        if (actual.Kind == TypeKind.Dyn)
        {
            Stand(actual, expected, bindings);
            return true;
        }

        if (actual.Kind == TypeKind.Error || expected.Kind == TypeKind.Dyn)
        {
            return true;
        }

        return actual.Kind == expected.Kind && actual.Arguments.Count == expected.Arguments.Count && All(actual.Arguments, expected.Arguments, bindings);
    }

    /// <summary>Binds each parameter in <paramref name="expected"/> as if met by <paramref name="dyn"/> (<c>dyn</c>, or the open type).</summary>
    private static void Stand(ExprType dyn, ExprType expected, Dictionary<string, ExprType> bindings)
    {
        if (expected.Kind == TypeKind.Parameter)
        {
            Fits(dyn, expected, bindings);
            return;
        }

        foreach (var argument in expected.Arguments)
        {
            Stand(dyn, argument, bindings);
        }
    }

    /// <summary>A type with what is still open in it settled to <c>dyn</c>: what the checker gives its callers.</summary>
    public static ExprType Settled(ExprType type) => type.Equals(ExprType.Open) ? ExprType.Dyn : type.Kind switch
    {
        TypeKind.List => ExprType.ListOf(Settled(type.Arguments[0])),
        TypeKind.Map => ExprType.MapOf(Settled(type.Arguments[0]), Settled(type.Arguments[1])),
        TypeKind.Type => ExprType.TypeOf(Settled(type.Arguments[0])),
        TypeKind.Optional => ExprType.OptionalOf(Settled(type.Arguments[0])),
        _ => type,
    };

    /// <summary>A type with its parameters replaced by what they were bound to (<c>dyn</c> when unbound).</summary>
    /// <remarks>
    /// With <paramref name="keepUnbound"/>, an unbound parameter stays a parameter, so a lambda can still bind it; with
    /// <paramref name="open"/>, it becomes the open type, which the checker settles later (<c>optional.none()</c>).
    /// </remarks>
    public static ExprType Substitute(ExprType type, Dictionary<string, ExprType> bindings, bool keepUnbound = false, bool open = false) => type.Kind switch
    {
        TypeKind.Parameter => bindings.TryGetValue(type.Name, out var bound) ? bound : keepUnbound ? type : open ? ExprType.Open : ExprType.Dyn,
        TypeKind.List => ExprType.ListOf(Substitute(type.Arguments[0], bindings, keepUnbound, open)),
        TypeKind.Map => ExprType.MapOf(Substitute(type.Arguments[0], bindings, keepUnbound, open), Substitute(type.Arguments[1], bindings, keepUnbound, open)),
        TypeKind.Type => ExprType.TypeOf(Substitute(type.Arguments[0], bindings, keepUnbound, open)),
        TypeKind.Optional => ExprType.OptionalOf(Substitute(type.Arguments[0], bindings, keepUnbound, open)),
        TypeKind.Function => ExprType.FunctionOf(
            Substitute(type.Arguments[type.Arguments.Count - 1], bindings, keepUnbound, open),
            [.. type.Arguments.Take(type.Arguments.Count - 1).Select(a => Substitute(a, bindings, keepUnbound, open))]),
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
    private static readonly ExprType OptionalA = ExprType.OptionalOf(A);
    private static readonly ExprType OptionalV = ExprType.OptionalOf(V);
    private static readonly ExprType[] Numbers = [ExprType.Int, ExprType.Uint, ExprType.Double];

    /// <summary>The accessors of a timestamp's parts, which the evaluator routes to <c>ValueOperations.TimePart</c>.</summary>
    public static readonly string[] Accessors =
        ["getFullYear", "getMonth", "getDate", "getDayOfMonth", "getDayOfWeek", "getDayOfYear", "getHours", "getMinutes", "getSeconds", "getMilliseconds"];

    private static readonly Dictionary<string, IReadOnlyList<FunctionOverload>> Table = Build();

    public static IReadOnlyList<FunctionOverload> Of(string name) => Table.TryGetValue(name, out var overloads) ? overloads : [];

    private static Dictionary<string, IReadOnlyList<FunctionOverload>> Build()
    {
        var ordered = new[] { ExprType.String, ExprType.Bytes, ExprType.Bool, ExprType.Timestamp, ExprType.Duration }.Concat(Numbers).ToArray();
        ExprType ts = ExprType.Timestamp, du = ExprType.Duration;
        var ordering = ordered.Select(t => (t, t)).Concat(
            from l in Numbers from r in Numbers where !l.Equals(r) select (l, r)).ToArray();
        var table = new Dictionary<string, FunctionOverload[]>(StringComparer.Ordinal)
        {
            [Operators.Add] = [
                .. Numbers.Concat([ExprType.String, ExprType.Bytes, ListA]).Select(t => Global(Operators.Add, t, t, t)),
                Global(Operators.Add, ts, ts, du), Global(Operators.Add, ts, du, ts), Global(Operators.Add, du, du, du)],
            [Operators.Subtract] = [
                .. Arithmetic(Operators.Subtract, Numbers),
                Global(Operators.Subtract, ts, ts, du), Global(Operators.Subtract, du, ts, ts), Global(Operators.Subtract, du, du, du)],
            [Operators.Multiply] = Arithmetic(Operators.Multiply, Numbers),
            [Operators.Divide] = Arithmetic(Operators.Divide, Numbers),
            [Operators.Remainder] = Arithmetic(Operators.Remainder, [ExprType.Int, ExprType.Uint]),
            [Operators.Negate] = [Global(Operators.Negate, ExprType.Int, ExprType.Int), Global(Operators.Negate, ExprType.Double, ExprType.Double)],
            [Operators.Index] = [
                Global(Operators.Index, A, ListA, ExprType.Int), Global(Operators.Index, A, ListA, ExprType.Uint), Global(Operators.Index, V, MapKv, K),
                Global(Operators.Index, OptionalA, ExprType.OptionalOf(ListA), ExprType.Int), Global(Operators.Index, OptionalV, ExprType.OptionalOf(MapKv), K)],

            // CEL's optional types: m[?k] and xs[?i], and what an optional value offers. optional.none()'s A is bound by nothing.
            [Operators.OptionalIndex] = [
                Global(Operators.OptionalIndex, OptionalA, ListA, ExprType.Int), Global(Operators.OptionalIndex, OptionalV, MapKv, K),
                Global(Operators.OptionalIndex, OptionalA, ExprType.OptionalOf(ListA), ExprType.Int), Global(Operators.OptionalIndex, OptionalV, ExprType.OptionalOf(MapKv), K)],
            [Optionals.Of] = [Global(Optionals.Of, OptionalA, A)],
            [Optionals.OfNonZeroValue] = [Global(Optionals.OfNonZeroValue, OptionalA, A)],
            [Optionals.None] = [Global(Optionals.None, OptionalA)],
            ["hasValue"] = [Receiver("hasValue", OptionalA, ExprType.Bool)],
            ["value"] = [Receiver("value", OptionalA, A)],
            ["or"] = [Receiver("or", OptionalA, OptionalA, OptionalA)],
            ["orValue"] = [Receiver("orValue", OptionalA, A, A)],
            [Operators.In] = [Global(Operators.In, ExprType.Bool, A, ListA), Global(Operators.In, ExprType.Bool, K, MapKv)],
            ["size"] = [.. new[] { ExprType.String, ExprType.Bytes, ListA, MapKv }.SelectMany(t => new[] { Global("size", ExprType.Int, t), Receiver("size", t, ExprType.Int) })],
            ["contains"] = [Receiver("contains", ExprType.String, ExprType.Bool, ExprType.String)],
            ["startsWith"] = [Receiver("startsWith", ExprType.String, ExprType.Bool, ExprType.String)],
            ["endsWith"] = [Receiver("endsWith", ExprType.String, ExprType.Bool, ExprType.String)],
            ["matches"] = [Receiver("matches", ExprType.String, ExprType.Bool, ExprType.String), Global("matches", ExprType.Bool, ExprType.String, ExprType.String)],
            ["int"] = Conversion("int", ExprType.Int, [.. Numbers, ExprType.String, ts]),
            ["uint"] = Conversion("uint", ExprType.Uint, [.. Numbers, ExprType.String]),
            ["double"] = Conversion("double", ExprType.Double, [.. Numbers, ExprType.String]),
            ["string"] = Conversion("string", ExprType.String, [.. Numbers, ExprType.String, ExprType.Bytes, ExprType.Bool, ts, du]),
            ["timestamp"] = Conversion("timestamp", ts, [ExprType.String, ExprType.Int, ts]),
            ["duration"] = Conversion("duration", du, [ExprType.String, du]),
            ["bytes"] = Conversion("bytes", ExprType.Bytes, [ExprType.String, ExprType.Bytes]),
            ["bool"] = Conversion("bool", ExprType.Bool, [ExprType.Bool, ExprType.String]),

            // dyn(x) is x, typed as any value: the checker stops assuming, as for data whose type is only known when it runs.
            ["dyn"] = [Global("dyn", ExprType.Dyn, A)],
            ["type"] = [Global("type", ExprType.TypeOf(A), A)],
        };
        // A timestamp's parts, in UTC or in a time zone; a duration's whole hours, minutes and seconds, and its milliseconds.
        foreach (var accessor in Accessors)
        {
            var onDuration = accessor is "getHours" or "getMinutes" or "getSeconds" or "getMilliseconds";
            table[accessor] = [
                Receiver(accessor, ts, ExprType.Int), Receiver(accessor, ts, ExprType.Int, ExprType.String),
                .. onDuration ? [Receiver(accessor, du, ExprType.Int)] : Array.Empty<FunctionOverload>()];
        }

        foreach (var op in new[] { Operators.Less, Operators.LessOrEqual, Operators.Greater, Operators.GreaterOrEqual })
        {
            table[op] = [.. ordering.Select(p => Global(op, ExprType.Bool, p.Item1, p.Item2))];
        }

        return table.ToDictionary(static p => p.Key, static p => Immutable.Copy(p.Value), StringComparer.Ordinal);
    }

    private static FunctionOverload[] Arithmetic(string name, ExprType[] types) => [.. types.Select(t => Global(name, t, t, t))];

    private static FunctionOverload[] Conversion(string name, ExprType result, ExprType[] from) => [.. from.Select(t => Global(name, result, t))];

    private static FunctionOverload Global(string name, ExprType result, params ExprType[] parameters) => new(name, null, parameters, result);

    private static FunctionOverload Receiver(string name, ExprType receiver, ExprType result, params ExprType[] parameters) => new(name, receiver, parameters, result);
}

/// <summary>The type names that denote type values: <c>int</c> is a value of type <c>type(int)</c>. <c>dyn</c> isn't one.</summary>
internal static class Denotations
{
    private static readonly Dictionary<string, ExprType> Named = new(StringComparer.Ordinal)
    {
        ["bool"] = ExprType.Bool,
        ["int"] = ExprType.Int,
        ["uint"] = ExprType.Uint,
        ["double"] = ExprType.Double,
        ["string"] = ExprType.String,
        ["bytes"] = ExprType.Bytes,
        ["list"] = ExprType.ListOf(ExprType.Dyn),
        ["map"] = ExprType.MapOf(ExprType.Dyn, ExprType.Dyn),
        ["null_type"] = ExprType.Null,
        ["type"] = ExprType.TypeOf(ExprType.Dyn),
        ["optional_type"] = ExprType.OptionalOf(ExprType.Dyn),
        ["google.protobuf.Timestamp"] = ExprType.Timestamp,
        ["google.protobuf.Duration"] = ExprType.Duration,
    };

    /// <summary>Whether a dotted type name starts with this part, so a selection from it may name a type.</summary>
    public static bool StartsDotted(string root) => root is "google" or ".google";

    /// <summary>The type a name denotes, from the root (<c>.int</c> too), or <c>null</c> when it denotes none.</summary>
    public static ExprType? Of(string name) => Named.TryGetValue(Unrooted(name), out var type) ? type : null;

    /// <summary>The type value a name denotes, or <c>null</c>.</summary>
    public static Values.Value? Value(string name) => Of(name) is null ? null : Values.Value.Type(Unrooted(name));

    private static string Unrooted(string name) => QualifiedNames.Rooted(name) ? name.Substring(1) : name;
}
