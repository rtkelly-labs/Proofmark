using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>
/// CEL's typing rules for literals, selections, lists, maps, conditions, choices and equality, over types alone: no
/// shape, no tree, no diagnostics. The <see cref="Checker"/> composes them with an <see cref="IShape"/>, and a binder
/// over other symbols composes the same rules with its own. A rule that returns <c>null</c> means the types don't fit,
/// and the caller says why. <c>dyn</c> fits anything, and an error type passes through without a second report.
/// </summary>
/// <example>
/// <code>
/// TypeRules.Literal(Value.Of(1L))                          ──▶ int
/// TypeRules.List([ExprType.Int, ExprType.String])          ──▶ list(dyn)
/// TypeRules.Field(ExprType.MapOf(ExprType.String, ExprType.Int)) ──▶ int
/// TypeRules.Field(ExprType.Int)                            ──▶ null
/// TypeRules.Equality(ExprType.Int, ExprType.String)        ──▶ null
/// </code>
/// </example>
public static class TypeRules
{
    /// <summary>The type of a literal value: <c>1 ──▶ int</c>, <c>'a' ──▶ string</c>, <c>null ──▶ null_type</c>.</summary>
    /// <param name="value">The literal.</param>
    /// <returns>Its type; a list or map value built in code is <c>list(dyn)</c> or <c>map(dyn, dyn)</c>.</returns>
    public static ExprType Literal(Value value) => value.Kind switch
    {
        ValueKind.Bool => ExprType.Bool,
        ValueKind.Int => ExprType.Int,
        ValueKind.Uint => ExprType.Uint,
        ValueKind.Double => ExprType.Double,
        ValueKind.String => ExprType.String,
        ValueKind.Bytes => ExprType.Bytes,
        ValueKind.Null => ExprType.Null,
        ValueKind.List => ExprType.ListOf(ExprType.Dyn),
        ValueKind.Map => ExprType.MapOf(ExprType.Dyn, ExprType.Dyn),
        ValueKind.Type => ExprType.TypeOf(Denotations.Of(((TypeValue)value).Name) ?? ExprType.Dyn),
        ValueKind.Timestamp => ExprType.Timestamp,
        ValueKind.Duration => ExprType.Duration,
        ValueKind.Optional => ExprType.OptionalOf(((OptionalValue)value).Inner is { } inner ? Literal(inner) : ExprType.Dyn),
        _ => ExprType.Error,
    };

    /// <summary>The type of a field selected from a value of <paramref name="operand"/>'s type: <c>map(string, V).f ──▶ V</c>.</summary>
    /// <param name="operand">The type selected from.</param>
    /// <returns>The field's type, or <c>null</c> when that type has no fields.</returns>
    /// <remarks>
    /// A field of an optional is an optional (<c>optional_type(map(string, V)).f ──▶ optional_type(V)</c>): selecting from
    /// an optional chains, as CEL's optional types define, giving none where the value or its field is missing.
    /// </remarks>
    public static ExprType? Field(ExprType operand) => operand.Kind switch
    {
        TypeKind.Error or TypeKind.Dyn => operand,
        TypeKind.Map when operand.Arguments[0].Kind is TypeKind.String or TypeKind.Dyn => operand.Arguments[1],
        TypeKind.Optional => Field(operand.Arguments[0]) is { } field ? Optional(field) : null,
        _ => null,
    };

    /// <summary>
    /// The type of an optional selection, <c>a.?f</c>: an optional of the field's type, which is none when the field is
    /// missing. <c>map(string, V).?f ──▶ optional_type(V)</c>; from an optional it chains, as <see cref="Field"/> does.
    /// </summary>
    /// <param name="operand">The type selected from.</param>
    /// <returns>The optional type, or <c>null</c> when that type has no fields.</returns>
    public static ExprType? OptionalField(ExprType operand)
        => operand.Kind == TypeKind.Optional ? Field(operand) : Field(operand) is { } field ? Optional(field) : null;

    /// <summary>
    /// The type an optional holds, for <c>[?x]</c>, <c>{?k: x}</c> and the variable of <c>optMap</c> and <c>optFlatMap</c>:
    /// <c>optional_type(int) ──▶ int</c>.
    /// </summary>
    /// <param name="optional">The optional's type.</param>
    /// <returns>The type it holds; <c>dyn</c> or an error passes through; <c>null</c> when the type is no optional.</returns>
    public static ExprType? Unwrapped(ExprType optional) => optional.Kind switch
    {
        TypeKind.Optional => optional.Arguments[0],
        TypeKind.Dyn or TypeKind.Error => optional,
        _ => null,
    };

    // An optional of a type; an error stays an error, so it is reported once.
    private static ExprType Optional(ExprType type) => type.Kind == TypeKind.Error ? type : ExprType.OptionalOf(type);

    /// <summary>The type of a list literal: its elements' one type, or <c>list(dyn)</c> when they differ.</summary>
    /// <param name="elements">The elements' types, in order.</param>
    /// <returns>The list type.</returns>
    public static ExprType List(IReadOnlyList<ExprType> elements) => ExprType.ListOf(Types.JoinAll(elements));

    /// <summary>Whether a value of this type can be a map key: an int, a uint, a bool or a string.</summary>
    /// <param name="key">The key's type.</param>
    /// <returns><c>true</c> when it can, or when it is <c>dyn</c> or an error.</returns>
    public static bool IsKey(ExprType key) => key.Kind is TypeKind.Int or TypeKind.Uint or TypeKind.Bool or TypeKind.String or TypeKind.Dyn or TypeKind.Error;

    /// <summary>The type of a map literal: its keys' one type and its values' one type, each <c>dyn</c> when they differ.</summary>
    /// <param name="keys">The keys' types, in order.</param>
    /// <param name="values">The values' types, in order.</param>
    /// <returns>The map type.</returns>
    public static ExprType Map(IReadOnlyList<ExprType> keys, IReadOnlyList<ExprType> values)
        => ExprType.MapOf(Types.JoinAll(keys), Types.JoinAll(values));

    /// <summary>Whether a value of this type can stand where a bool is needed: an operand of <c>&amp;&amp;</c>, <c>||</c> or <c>!</c>, or a condition.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for <c>bool</c>, <c>dyn</c> or an error.</returns>
    public static bool IsCondition(ExprType type) => type.Kind is TypeKind.Bool or TypeKind.Dyn or TypeKind.Error;

    /// <summary>The type of <c>c ? a : b</c>, from its branches: <c>(int, int) ──▶ int</c>, <c>(list(int), list(dyn)) ──▶ list(dyn)</c>.</summary>
    /// <param name="whenTrue">The first branch's type.</param>
    /// <param name="whenFalse">The second branch's type.</param>
    /// <returns>The joined type, an error when either branch is one, or <c>null</c> when the branches can't hold the same values.</returns>
    public static ExprType? Branches(ExprType whenTrue, ExprType whenFalse)
    {
        // Stryker disable once Logical,Block : an error branch is compatible with any other and unifies to an error, so the early return only saves work
        if (whenTrue.Kind == TypeKind.Error || whenFalse.Kind == TypeKind.Error)
        {
            return ExprType.Error;
        }

        return Types.Compatible(whenTrue, whenFalse) ? Types.Unify(whenTrue, whenFalse) : null;
    }

    /// <summary>The type of <c>a == b</c> or <c>a != b</c>: <c>bool</c> when the sides could be equal, or one is <c>null</c>.</summary>
    /// <param name="left">The left side's type.</param>
    /// <param name="right">The right side's type.</param>
    /// <returns><c>bool</c>; an error when either side is one; or <c>null</c> when the sides can never be equal.</returns>
    public static ExprType? Equality(ExprType left, ExprType right)
    {
        if (left.Kind == TypeKind.Error || right.Kind == TypeKind.Error)
        {
            return ExprType.Error;
        }

        return Types.Compatible(left, right) || left.Kind == TypeKind.Null || right.Kind == TypeKind.Null ? ExprType.Bool : null;
    }
}

/// <summary>
/// CEL's operators and built-in functions as overloads over types: what <c>int + int</c>, <c>size(list(A))</c> or
/// <c>'a'.contains('b')</c> give. The <see cref="Checker"/> tries these before a shape's own functions; a binder over
/// other symbols composes the same table with its own.
/// </summary>
/// <example>
/// <code>
/// OperatorRules.Resolve(Operators.Add, null, [ExprType.Int, ExprType.Int])           ──▶ int
/// OperatorRules.Resolve(Operators.Index, null, [ExprType.ListOf(ExprType.String), ExprType.Int]) ──▶ string
/// OperatorRules.Resolve("size", ExprType.String, [])                                  ──▶ int
/// OperatorRules.Resolve(Operators.Add, null, [ExprType.Int, ExprType.String])        ──▶ null
/// </code>
/// </example>
public static class OperatorRules
{
    /// <summary>The built-in overloads of an operator (named as in <see cref="Operators"/>) or function.</summary>
    /// <param name="function">The operator or function name.</param>
    /// <returns>Its overloads, receiver forms included; none for a name CEL doesn't define.</returns>
    public static IReadOnlyList<FunctionOverload> Overloads(string function) => Builtins.Of(function);

    /// <summary>The result of the first built-in overload that takes these positional argument types.</summary>
    /// <param name="function">The operator or function name.</param>
    /// <param name="receiver">The receiver's type for <c>a.f(...)</c>, or <c>null</c> for <c>f(...)</c>.</param>
    /// <param name="arguments">The arguments' types, in order.</param>
    /// <returns>The result type, its type parameters bound; or <c>null</c> when no overload fits.</returns>
    public static ExprType? Resolve(string function, ExprType? receiver, IReadOnlyList<ExprType> arguments)
    {
        var bindings = new Dictionary<string, ExprType>(StringComparer.Ordinal);
        var order = Identity(arguments.Count);
        foreach (var overload in Overloads(function))
        {
            bindings.Clear();
            if ((overload.Receiver is null) == (receiver is null) && Fits(overload, receiver, arguments, order, bindings))
            {
                return Types.Settled(Types.Substitute(overload.Result, bindings));
            }
        }

        return null;
    }

    /// <summary>
    /// Whether one overload takes a receiver and arguments, parameter <c>p</c> taking argument <c>order[p]</c>, binding
    /// its type parameters into <paramref name="bindings"/>. A <c>null</c> argument type (a spec surface lambda, which the
    /// checker fits to the bound parameter afterwards) is skipped. Allocation-free: the checker runs it per overload tried.
    /// </summary>
    internal static bool Fits(FunctionOverload overload, ExprType? receiver, IReadOnlyList<ExprType?> arguments, int[] order, Dictionary<string, ExprType> bindings)
    {
        if (overload.Parameters.Count != arguments.Count || (receiver is not null && !Types.Fits(receiver, overload.Receiver!, bindings)))
        {
            return false;
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[order[i]] is { } type && !Types.Fits(type, overload.Parameters[i], bindings))
            {
                return false;
            }
        }

        return true;
    }

    // Positional arguments in order, shared by every call without names: Fits reads only the first count entries, so a
    // longer table serves. It only grows; two threads that race each build a correct one.
    private static int[] _identity = [];

    /// <summary>The order that gives parameter <c>p</c> argument <c>p</c>, for <paramref name="count"/> arguments.</summary>
    internal static int[] Identity(int count)
    {
        var identity = _identity;
        if (identity.Length < count)
        {
            _identity = identity = [.. Enumerable.Range(0, count)];
        }

        return identity;
    }
}

/// <summary>
/// CEL's macro rules over types: what a macro loops over, and what it gives. <c>all</c>, <c>exists</c> and
/// <c>exists_one</c> give a bool; <c>filter</c> a list of the items; <c>map</c> a list of the transform's results.
/// </summary>
/// <example>
/// <code>
/// MacroRules.Item(ExprType.ListOf(ExprType.Int))              ──▶ int
/// MacroRules.Item(ExprType.MapOf(ExprType.String, ExprType.Int)) ──▶ string
/// MacroRules.Result("filter", ExprType.Int, null)             ──▶ list(int)
/// MacroRules.Result("map", ExprType.Int, ExprType.String)     ──▶ list(string)
/// </code>
/// </example>
public static class MacroRules
{
    /// <summary>The type a macro's variable takes: a list's items, or a map's keys.</summary>
    /// <param name="range">The type looped over.</param>
    /// <returns>The item type; <c>dyn</c> or an error passes through; <c>null</c> when the type can't be looped over.</returns>
    public static ExprType? Item(ExprType range) => range.Kind switch
    {
        TypeKind.List or TypeKind.Map => range.Arguments[0],
        TypeKind.Dyn or TypeKind.Error => range,
        _ => null,
    };

    /// <summary>
    /// The types a two-variable macro's variables take: over a list, an int index and the items; over a map, the keys
    /// and the values.
    /// </summary>
    /// <param name="range">The type looped over.</param>
    /// <returns>The two types; <c>dyn</c> or an error passes through to both; <c>null</c> when the type can't be looped over.</returns>
    public static (ExprType Key, ExprType Value)? Pair(ExprType range) => range.Kind switch
    {
        TypeKind.List => (ExprType.Int, range.Arguments[0]),
        TypeKind.Map => (range.Arguments[0], range.Arguments[1]),
        TypeKind.Dyn or TypeKind.Error => (range, range),
        _ => null,
    };

    /// <summary>The type a macro gives, once its condition (if any) is a bool.</summary>
    /// <param name="macro">
    /// The macro: <c>all</c>, <c>exists</c>, <c>exists_one</c>, <c>existsOne</c>, <c>filter</c>, <c>map</c>,
    /// <c>transformList</c> or <c>transformMap</c>.
    /// </param>
    /// <param name="item">The variable's type, from <see cref="Item"/>; for <c>transformMap</c>, the key's, from <see cref="Pair"/>.</param>
    /// <param name="transform">The type of the transform of <c>map</c>, <c>transformList</c> or <c>transformMap</c>; unused by the other macros.</param>
    /// <returns>The result type, or <c>null</c> for a name that is no macro.</returns>
    /// <remarks>
    /// <c>optMap</c> gives an optional of its transform's type; <c>optFlatMap</c> gives its transform's type, which
    /// <see cref="TypeRules.Unwrapped"/> must accept. Their variable takes the optional's value (<see cref="TypeRules.Unwrapped"/>).
    /// </remarks>
    public static ExprType? Result(string macro, ExprType item, ExprType? transform) => macro switch
    {
        "all" or "exists" or "exists_one" or "existsOne" => ExprType.Bool,
        "filter" => ExprType.ListOf(item),
        "map" or "transformList" => ExprType.ListOf(transform ?? ExprType.Dyn),
        "transformMap" => ExprType.MapOf(item, transform ?? ExprType.Dyn),
        "optMap" => ExprType.OptionalOf(transform ?? ExprType.Dyn),
        "optFlatMap" => transform ?? ExprType.OptionalOf(ExprType.Dyn),
        _ => null,
    };
}
