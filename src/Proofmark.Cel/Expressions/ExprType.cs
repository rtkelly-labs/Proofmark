using System.Text;

namespace Proofmark.Expressions;

/// <summary>The kinds of type the checker knows; the set is closed.</summary>
public enum TypeKind
{
    /// <summary>Any value, known only when it runs (data such as JSON).</summary>
    Dyn,

    /// <summary><c>null</c>.</summary>
    Null,

    /// <summary><c>bool</c>.</summary>
    Bool,

    /// <summary><c>int</c>.</summary>
    Int,

    /// <summary><c>uint</c>.</summary>
    Uint,

    /// <summary><c>double</c>.</summary>
    Double,

    /// <summary><c>string</c>.</summary>
    String,

    /// <summary><c>bytes</c>.</summary>
    Bytes,

    /// <summary><c>list(T)</c>.</summary>
    List,

    /// <summary><c>map(K, V)</c>.</summary>
    Map,

    /// <summary>A function a lambda can stand for: <c>(A, B) -> R</c>.</summary>
    Function,

    /// <summary>A type parameter of a generic overload, such as the <c>A</c> in <c>list(A)</c>.</summary>
    Parameter,

    /// <summary>The type of an expression that already failed to check; it raises no further diagnostics.</summary>
    Error,

    /// <summary>The type of a type value: <c>type(int)</c> for <c>int</c> or <c>type(1)</c>.</summary>
    Type,

    /// <summary><c>google.protobuf.Timestamp</c>: a point in time.</summary>
    Timestamp,

    /// <summary><c>google.protobuf.Duration</c>: a span of time.</summary>
    Duration,

    /// <summary><c>optional_type(T)</c>: a value of <c>T</c> or none, from CEL's optional types.</summary>
    Optional,
}

/// <summary>A type, as the checker sees it.</summary>
/// <example>
/// <code>
/// ExprType.ListOf(ExprType.Int).ToString()                    ──▶ "list(int)"
/// ExprType.MapOf(ExprType.String, ExprType.Dyn).ToString()   ──▶ "map(string, dyn)"
/// </code>
/// </example>
public sealed class ExprType : IEquatable<ExprType>
{
    private ExprType(TypeKind kind, string? name = null, IReadOnlyList<ExprType>? arguments = null)
    {
        Kind = kind;
        Name = name ?? string.Empty;
        Arguments = arguments is null ? [] : Immutable.Copy(arguments);
    }

    /// <summary>Any value.</summary>
    public static ExprType Dyn { get; } = new(TypeKind.Dyn);

    /// <summary><c>null</c>.</summary>
    public static ExprType Null { get; } = new(TypeKind.Null);

    /// <summary><c>bool</c>.</summary>
    public static ExprType Bool { get; } = new(TypeKind.Bool);

    /// <summary><c>int</c>.</summary>
    public static ExprType Int { get; } = new(TypeKind.Int);

    /// <summary><c>uint</c>.</summary>
    public static ExprType Uint { get; } = new(TypeKind.Uint);

    /// <summary><c>double</c>.</summary>
    public static ExprType Double { get; } = new(TypeKind.Double);

    /// <summary><c>string</c>.</summary>
    public static ExprType String { get; } = new(TypeKind.String);

    /// <summary><c>bytes</c>.</summary>
    public static ExprType Bytes { get; } = new(TypeKind.Bytes);

    /// <summary>The type of an expression that already failed to check.</summary>
    public static ExprType Error { get; } = new(TypeKind.Error);

    /// <summary><c>google.protobuf.Timestamp</c>.</summary>
    public static ExprType Timestamp { get; } = new(TypeKind.Timestamp);

    /// <summary><c>google.protobuf.Duration</c>.</summary>
    public static ExprType Duration { get; } = new(TypeKind.Duration);

    /// <summary>
    /// The type of something not yet constrained, such as what <c>optional.none()</c> holds: it fits anything, as
    /// <c>dyn</c> does, but where it meets another type it takes that type (<c>[optional.none(), optional.of(1)]</c> is a
    /// list of <c>optional_type(int)</c>). The checker settles what is left of it to <c>dyn</c>, so no caller sees it.
    /// </summary>
    internal static ExprType Open { get; } = new(TypeKind.Dyn, "?");

    /// <summary>What kind of type this is.</summary>
    public TypeKind Kind { get; }

    /// <summary>The name of a type parameter; empty for other types.</summary>
    public string Name { get; }

    /// <summary>
    /// The type arguments: a list's element type; a map's key and value types; a function's parameter types
    /// followed by its result type. Empty for other types.
    /// </summary>
    public IReadOnlyList<ExprType> Arguments { get; }

    /// <summary>A list of a type.</summary>
    /// <param name="element">The element type.</param>
    /// <returns><c>list(element)</c>.</returns>
    public static ExprType ListOf(ExprType element) => new(TypeKind.List, null, [element ?? Dyn]);

    /// <summary>A map from one type to another.</summary>
    /// <param name="key">The key type.</param>
    /// <param name="value">The value type.</param>
    /// <returns><c>map(key, value)</c>.</returns>
    public static ExprType MapOf(ExprType key, ExprType value) => new(TypeKind.Map, null, [key ?? Dyn, value ?? Dyn]);

    /// <summary>The type of a type value, such as <c>int</c> or <c>type(x)</c>.</summary>
    /// <param name="type">The type the value denotes.</param>
    /// <returns><c>type(type)</c>; any two such types may be compared with <c>==</c>.</returns>
    public static ExprType TypeOf(ExprType type) => new(TypeKind.Type, null, [type ?? Dyn]);

    /// <summary>An optional of a type, from CEL's optional types: what <c>optional.of(x)</c> and <c>m.?key</c> give.</summary>
    /// <param name="type">The type of the value it may hold.</param>
    /// <returns><c>optional_type(type)</c>.</returns>
    public static ExprType OptionalOf(ExprType type) => new(TypeKind.Optional, null, [type ?? Dyn]);

    /// <summary>A function, which a lambda argument can stand for.</summary>
    /// <param name="result">The result type.</param>
    /// <param name="parameters">The parameter types.</param>
    /// <returns><c>(parameters) -> result</c>.</returns>
    public static ExprType FunctionOf(ExprType result, params ExprType[] parameters) => new(TypeKind.Function, null, [.. parameters ?? [], result ?? Dyn]);

    /// <summary>A type parameter, for a generic overload such as <c>(list(A)) -> A</c>.</summary>
    /// <param name="name">The parameter's name.</param>
    /// <returns>The type parameter.</returns>
    public static ExprType ParameterOf(string name) => new(TypeKind.Parameter, name);

    /// <summary>Whether two types are the same.</summary>
    /// <param name="other">The other type.</param>
    /// <returns><c>true</c> when they are the same.</returns>
    public bool Equals(ExprType? other)
        => other is not null && other.Kind == Kind && string.Equals(other.Name, Name, StringComparison.Ordinal)
            && other.Arguments.SequenceEqual(Arguments);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is ExprType other && Equals(other);

    /// <inheritdoc/>
    // Stryker disable once Arithmetic : GetHashCode only promises equal types equal hashes
    public override int GetHashCode() => ((int)Kind * 31) + Arguments.Count;

    /// <summary>The type in CEL's notation.</summary>
    /// <returns><c>int</c>, <c>list(string)</c>, <c>map(string, int)</c>, <c>(int) -> bool</c>.</returns>
    public override string ToString()
    {
        var text = new StringBuilder();
        switch (Kind)
        {
            case TypeKind.List:
                text.Append("list(").Append(Arguments[0]).Append(')');
                break;
            case TypeKind.Map:
                text.Append("map(").Append(Arguments[0]).Append(", ").Append(Arguments[1]).Append(')');
                break;
            case TypeKind.Function:
                text.Append('(').Append(string.Join(", ", Arguments.Take(Arguments.Count - 1))).Append(") -> ").Append(Arguments[Arguments.Count - 1]);
                break;
            case TypeKind.Parameter:
                text.Append(Name);
                break;
            case TypeKind.Type:
                text.Append("type(").Append(Arguments[0]).Append(')');
                break;
            case TypeKind.Optional:
                text.Append("optional_type(").Append(Arguments[0]).Append(')');
                break;
            default:
                text.Append(Keyword());
                break;
        }

        return text.ToString();
    }

    /// <summary>The type in a sentence: <c>an int</c>, <c>a list of ints</c>.</summary>
    internal string Describe() => Kind switch
    {
        TypeKind.Dyn => "a value of any type",
        TypeKind.Null => "null",
        TypeKind.Bool => "a bool",
        TypeKind.Int => "an int",
        TypeKind.Uint => "a uint",
        TypeKind.Double => "a double",
        TypeKind.String => "a string",
        TypeKind.Bytes => "bytes",
        TypeKind.List => Arguments[0].Kind is TypeKind.Dyn or TypeKind.Parameter ? "a list" : $"a list of {Arguments[0].Plural()}",
        TypeKind.Map => "a map",
        TypeKind.Function => "a function",
        TypeKind.Parameter => "a value",
        TypeKind.Type => "a type",
        TypeKind.Timestamp => "a timestamp",
        TypeKind.Duration => "a duration",
        TypeKind.Optional => "an optional",
        _ => "an error",
    };

    /// <summary>The conversion function that makes a value of this type, if there is one.</summary>
    internal string? Conversion() => Kind switch
    {
        TypeKind.Bool => "bool",
        TypeKind.Int => "int",
        TypeKind.Uint => "uint",
        TypeKind.Double => "double",
        TypeKind.String => "string",
        TypeKind.Bytes => "bytes",
        _ => null,
    };

    private string Plural() => Kind switch
    {
        TypeKind.Bytes => "bytes",
        TypeKind.List => "lists",
        TypeKind.Map => "maps",
        TypeKind.Function => "functions",
        TypeKind.Type => "types",
        TypeKind.Timestamp => "timestamps",
        TypeKind.Duration => "durations",
        TypeKind.Optional => "optionals",
        _ => Keyword() + "s",
    };


    private string Keyword() => Kind switch
    {
        TypeKind.Dyn => "dyn",
        TypeKind.Null => "null_type",
        TypeKind.Bool => "bool",
        TypeKind.Int => "int",
        TypeKind.Uint => "uint",
        TypeKind.Double => "double",
        TypeKind.String => "string",
        TypeKind.Bytes => "bytes",
        TypeKind.Timestamp => "google.protobuf.Timestamp",
        TypeKind.Duration => "google.protobuf.Duration",
        _ => "error",
    };
}
