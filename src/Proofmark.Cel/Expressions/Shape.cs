namespace Proofmark.Expressions;

/// <summary>
/// What names mean when an expression is checked: the variables in scope and the functions beyond the built-in
/// ones. A shape supplies types only; behaviour comes from claims. <see cref="Shape"/> is a declared shape; a
/// generator or a host can supply its own.
/// </summary>
public interface IShape
{
    /// <summary>The names of the variables in scope, for messages that list what could have been meant.</summary>
    IEnumerable<string> VariableNames { get; }

    /// <summary>The type of a variable, or <c>null</c> when the shape has no such variable.</summary>
    /// <param name="name">The variable name.</param>
    /// <returns>The type, or <c>null</c>.</returns>
    ExprType? Variable(string name);

    /// <summary>The overloads of a function beyond the built-in ones; empty when there are none.</summary>
    /// <param name="name">The function name.</param>
    /// <returns>The overloads, global and receiver alike.</returns>
    IReadOnlyList<FunctionOverload> Functions(string name);
}

/// <summary>One overload of a function: <c>size(string) -> int</c>, or the receiver form <c>string.size() -> int</c>.</summary>
/// <param name="Name">The function name.</param>
/// <param name="Receiver">The receiver's type for a receiver call, or <c>null</c> for a global call.</param>
/// <param name="Parameters">The parameter types; a lambda argument fits a <see cref="TypeKind.Function"/> parameter.</param>
/// <param name="Result">The result type.</param>
public sealed record FunctionOverload(string Name, ExprType? Receiver, IReadOnlyList<ExprType> Parameters, ExprType Result)
{
    private readonly IReadOnlyList<ExprType> _parameters = Frozen.Copy(Parameters);

    /// <summary>The parameter types, snapshotted so a caller's list can't change the overload.</summary>
    public IReadOnlyList<ExprType> Parameters
    {
        get => _parameters;
        init => _parameters = Frozen.Copy(value);
    }

    private readonly IReadOnlyList<string> _parameterNames = [];

    /// <summary>
    /// The parameter names, one for each parameter, which named arguments (<c>NewPet(name: "Rex")</c>) bind to; empty
    /// when the overload takes its arguments by position only, as the built-in functions do.
    /// </summary>
    public IReadOnlyList<string> ParameterNames
    {
        get => _parameterNames;
        init => _parameterNames = [.. value ?? []];
    }

    /// <summary>The overload in CEL's notation, with its parameter names when it has them.</summary>
    /// <returns><c>string.contains(string) -> bool</c>, <c>size(list(A)) -> int</c>, or <c>NewPet(name: string) -> Pet</c>.</returns>
    public override string ToString()
        => $"{(Receiver is null ? string.Empty : Receiver.ToString() + ".")}{Name}({string.Join(", ", Parameters.Select((p, i) => Named(i) + p))}) -> {Result}";

    /// <summary>The name of a parameter followed by a colon, or nothing when the parameters aren't all named.</summary>
    internal string Named(int parameter) => ParameterNames.Count == Parameters.Count ? ParameterNames[parameter] + ": " : string.Empty;
}

/// <summary>A declared shape: variables and functions given in code. Each <c>With</c> gives a new shape.</summary>
/// <example>
/// <code>
/// Shape.Empty.WithVariable("total", ExprType.Int)  ──▶  "total > 100" checks as a bool
/// </code>
/// </example>
public sealed class Shape : IShape
{
    private readonly Dictionary<string, ExprType> _variables;
    private readonly Dictionary<string, IReadOnlyList<FunctionOverload>> _functions;

    private Shape(Dictionary<string, ExprType> variables, Dictionary<string, IReadOnlyList<FunctionOverload>> functions)
    {
        _variables = variables;
        _functions = functions;
    }

    /// <summary>A shape with no variables and no functions beyond the built-in ones.</summary>
    public static Shape Empty { get; } = new(new(StringComparer.Ordinal), new(StringComparer.Ordinal));

    /// <inheritdoc/>
    public IEnumerable<string> VariableNames => _variables.Keys.OrderBy(static n => n, StringComparer.Ordinal);

    /// <summary>This shape with a variable added (or its type replaced).</summary>
    /// <param name="name">The variable name.</param>
    /// <param name="type">The variable's type.</param>
    /// <returns>The new shape.</returns>
    public Shape WithVariable(string name, ExprType type)
        => new(new(_variables, StringComparer.Ordinal) { [name] = type ?? ExprType.Dyn }, _functions);

    /// <summary>This shape with a function overload added.</summary>
    /// <param name="overload">The overload.</param>
    /// <returns>The new shape.</returns>
    public Shape WithFunction(FunctionOverload overload)
    {
        var functions = _functions.ToDictionary(static p => p.Key, static p => p.Value, StringComparer.Ordinal);
        if (overload is not null)
        {
            var existing = functions.TryGetValue(overload.Name, out var list) ? list : [];
            functions[overload.Name] = Frozen.Copy([.. existing, overload]);
        }

        return new Shape(_variables, functions);
    }

    /// <inheritdoc/>
    public ExprType? Variable(string name) => _variables.TryGetValue(name, out var type) ? type : null;

    /// <inheritdoc/>
    public IReadOnlyList<FunctionOverload> Functions(string name) => _functions.TryGetValue(name, out var overloads) ? overloads : [];
}
