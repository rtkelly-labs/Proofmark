using System.Collections.ObjectModel;
using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>The kinds of node in an expression tree: CEL's, plus the lambda. The set is closed.</summary>
public enum ExprKind
{
    /// <summary>A literal value: <c>1</c>, <c>"a"</c>, <c>null</c>.</summary>
    Constant,

    /// <summary>A name: <c>items</c>.</summary>
    Identifier,

    /// <summary>A field selection, <c>a.b</c>, or a presence test, <c>has(a.b)</c>.</summary>
    Select,

    /// <summary>A function call, a receiver call or an operator: <c>size(a)</c>, <c>a.contains(b)</c>, <c>a + b</c>.</summary>
    Call,

    /// <summary>A list: <c>[1, 2]</c>.</summary>
    List,

    /// <summary>A map: <c>{"a": 1}</c>.</summary>
    Map,

    /// <summary>A loop over a list or map, which a macro such as <c>all</c> or <c>map</c> expands into.</summary>
    Comprehension,

    /// <summary>A lambda, <c>x => x + 1</c>, which only ever appears as a call argument.</summary>
    Lambda,
}

/// <summary>
/// An immutable expression tree node. Two trees are equal when they have the same shape and content; where they
/// sit in the source (<see cref="Span"/>) does not count, so a printed and re-parsed tree equals the original.
/// </summary>
/// <example>
/// <code>
/// Parser.Parse("a + 1").Expression ──▶ CallExpr("_+_", [IdentifierExpr("a"), ConstantExpr(1)])
/// </code>
/// </example>
public abstract class Expr : IEquatable<Expr>
{
    private protected Expr(Span span, int depth)
    {
        Span = span;
        Depth = depth;
    }

    /// <summary>What kind of node this is.</summary>
    public abstract ExprKind Kind { get; }

    /// <summary>Where the node is in its source; an empty span for a node built in code.</summary>
    public Span Span { get; }

    /// <summary>How many nodes deep the tree is, counting this one.</summary>
    internal int Depth { get; }

    /// <summary>Whether two trees have the same shape and content, wherever they sit in the source.</summary>
    /// <param name="other">The other tree.</param>
    /// <returns><c>true</c> when they are equal.</returns>
    public bool Equals(Expr? other) => other is not null && other.Kind == Kind && Same(other);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Expr other && Equals(other);

    /// <inheritdoc/>
    // Stryker disable once Arithmetic,Bitwise : GetHashCode only promises equal trees equal hashes
    public override int GetHashCode() => ((int)Kind * 397) ^ Hash();

    /// <summary>The expression as text, which parses back to an equal tree.</summary>
    /// <returns>The printed expression.</returns>
    public override string ToString() => Printer.Print(this);

    // Every node is built through these, so they take no params array, iterator or delegate.
    private protected static int Deepest(Expr? child) => 1 + (child?.Depth ?? 0);

    private protected static int Deepest(params Expr[] children) => Deepest((IReadOnlyList<Expr>)children);

    private protected static int Deepest(IReadOnlyList<Expr> children)
    {
        var deepest = 0;
        for (var i = 0; i < children.Count; i++)
        {
            deepest = Math.Max(deepest, children[i].Depth);
        }

        return 1 + deepest;
    }

    private protected static int Deepest(IReadOnlyList<MapEntry> entries)
    {
        var deepest = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            deepest = Math.Max(deepest, Math.Max(entries[i].Key.Depth, entries[i].Value.Depth));
        }

        return 1 + deepest;
    }

    /// <summary>A read-only copy of what a caller passed, so changing their collection later can't change the tree.</summary>
    private protected static IReadOnlyList<T> Frozen<T>(IEnumerable<T>? items) => new ReadOnlyCollection<T>(items?.ToArray() ?? []);

    /// <summary>A read-only copy of names, a missing one read as empty.</summary>
    private protected static IReadOnlyList<string> FrozenNames(IEnumerable<string>? names) => Frozen(names?.Select(static n => n ?? string.Empty));

    /// <summary>A hash of items in order.</summary>
    private protected static int HashAll<T>(IEnumerable<T> items, Func<T, int> hash)
    {
        var total = 17;
        foreach (var item in items)
        {
            total = unchecked((total * 31) + hash(item));
        }

        return total;
    }

    private protected static bool SameAll(IReadOnlyList<Expr> left, IReadOnlyList<Expr> right)
        => left.Count == right.Count && left.Zip(right, static (a, b) => a.Equals(b)).All(static same => same);

    private protected abstract bool Same(Expr other);

    private protected abstract int Hash();
}

/// <summary>A literal value.</summary>
/// <param name="value">The value.</param>
/// <param name="span">Where it is in the source.</param>
public sealed class ConstantExpr(Value value, Span span = default) : Expr(span, 1)
{
    /// <inheritdoc/>
    public override ExprKind Kind => ExprKind.Constant;

    /// <summary>The value.</summary>
    public Value Value { get; } = value ?? Value.Null;

    private protected override bool Same(Expr other) => Value.Equals(((ConstantExpr)other).Value);

    private protected override int Hash() => Value.GetHashCode();
}

/// <summary>A name, resolved against the shape when checked and against the bindings when run.</summary>
/// <param name="name">The name.</param>
/// <param name="span">Where it is in the source.</param>
public sealed class IdentifierExpr(string name, Span span = default) : Expr(span, 1)
{
    /// <inheritdoc/>
    public override ExprKind Kind => ExprKind.Identifier;

    /// <summary>The name.</summary>
    public string Name { get; } = name ?? string.Empty;

    private protected override bool Same(Expr other) => string.Equals(Name, ((IdentifierExpr)other).Name, StringComparison.Ordinal);

    private protected override int Hash() => StringComparer.Ordinal.GetHashCode(Name);
}

/// <summary>A field selection, <c>a.b</c>; or, when <see cref="IsTest"/>, the presence test <c>has(a.b)</c>.</summary>
/// <param name="operand">The value selected from.</param>
/// <param name="field">The field name.</param>
/// <param name="isTest">Whether this is the presence test <c>has(a.b)</c>.</param>
/// <param name="span">Where it is in the source.</param>
/// <exception cref="ArgumentNullException"><paramref name="field"/> is null.</exception>
/// <exception cref="ArgumentException"><paramref name="field"/> is empty or can't be written as a field name.</exception>
public sealed class SelectExpr(Expr operand, string field, bool isTest = false, Span span = default) : Expr(span, Deepest(operand))
{
    /// <inheritdoc/>
    public override ExprKind Kind => ExprKind.Select;

    /// <summary>The value selected from.</summary>
    public Expr Operand { get; } = operand;

    /// <summary>The field name.</summary>
    public string Field { get; } = ValidField(field);

    /// <summary>Whether this is the presence test <c>has(a.b)</c> rather than the selection <c>a.b</c>.</summary>
    public bool IsTest { get; } = isTest;

    private protected override bool Same(Expr other)
        => other is SelectExpr s && s.IsTest == IsTest && string.Equals(s.Field, Field, StringComparison.Ordinal) && s.Operand.Equals(Operand);

    // Stryker disable once Bitwise : GetHashCode only promises equal trees equal hashes
    private protected override int Hash() => StringComparer.Ordinal.GetHashCode(Field) ^ Operand.GetHashCode();

    private static string ValidField(string field)
    {
        ArgumentNullException.ThrowIfNull(field, nameof(field));

        if (field.Length == 0)
        {
            throw new ArgumentException("A field name can't be empty; write a map key and index with it instead.", nameof(field));
        }

        foreach (var c in field)
        {
            if (!Lexer.IsQuotable(c))
            {
                throw new ArgumentException("A field name can't hold that character; write a key and index with it instead.", nameof(field));
            }
        }

        return field;
    }
}

/// <summary>
/// A call: a function (<c>size(a)</c>), a receiver call (<c>a.contains(b)</c>, with a <see cref="Target"/>), or an
/// operator, named as in <see cref="Operators"/> (<c>a + b</c> is a call of <c>_+_</c>). Positional arguments come
/// first, then named ones (<c>NewPet("Rex", age: 3)</c>), whose names are <see cref="Names"/>.
/// </summary>
/// <param name="target">The receiver, or <c>null</c> for a function call.</param>
/// <param name="function">The function or operator name.</param>
/// <param name="arguments">The arguments, in order.</param>
/// <param name="span">Where it is in the source.</param>
/// <param name="names">The names of the trailing named arguments, in order; none when every argument is positional.</param>
public sealed class CallExpr(Expr? target, string function, IReadOnlyList<Expr> arguments, Span span = default, IReadOnlyList<string>? names = null)
    : Expr(span, Math.Max(Deepest(target), Deepest(arguments ?? [])))
{
    /// <inheritdoc/>
    public override ExprKind Kind => ExprKind.Call;

    /// <summary>The receiver, or <c>null</c> for a function call or an operator.</summary>
    public Expr? Target { get; } = target;

    /// <summary>The function or operator name.</summary>
    public string Function { get; } = function ?? string.Empty;

    /// <summary>The arguments, in order.</summary>
    public IReadOnlyList<Expr> Arguments { get; } = Frozen(arguments);

    /// <summary>
    /// The names of the last <c>Names.Count</c> arguments, in order: <c>["age"]</c> for <c>NewPet("Rex", age: 3)</c>.
    /// Never more than there are arguments; extra leading names given in code are dropped.
    /// </summary>
    public IReadOnlyList<string> Names { get; } = FrozenNames((names ?? []).Skip(Math.Max(0, (names?.Count ?? 0) - (arguments?.Count ?? 0))));

    /// <summary>Where a binary operator's symbol is, as the parser read it; empty for any other call or one built in code.</summary>
    internal Span OperatorSpan { get; init; }

    private protected override bool Same(Expr other)
        => other is CallExpr c && string.Equals(c.Function, Function, StringComparison.Ordinal)
            && (c.Target is null ? Target is null : c.Target.Equals(Target))
            && SameAll(c.Arguments, Arguments)
            && c.Names.SequenceEqual(Names, StringComparer.Ordinal);

    // Stryker disable once Bitwise,Arithmetic : GetHashCode only promises equal trees equal hashes
    private protected override int Hash()
        => StringComparer.Ordinal.GetHashCode(Function) ^ (Target?.GetHashCode() ?? 0) ^ HashAll(Arguments, static a => a.GetHashCode())
            ^ (HashAll(Names, StringComparer.Ordinal.GetHashCode) * 7);
}

/// <summary>A list, <c>[1, 2]</c>; or, with optional elements, <c>[?m.?a, 2]</c>, which leaves out each optional that has no value.</summary>
/// <param name="elements">The elements, in order.</param>
/// <param name="span">Where it is in the source.</param>
/// <param name="optionalIndices">The positions of the elements written with <c>?</c>, as CEL's optional types allow; none by default.</param>
public sealed class ListExpr(IReadOnlyList<Expr> elements, Span span = default, IReadOnlyList<int>? optionalIndices = null) : Expr(span, Deepest(elements ?? []))
{
    /// <inheritdoc/>
    public override ExprKind Kind => ExprKind.List;

    // Which elements are optional, by position; none for the usual list, which has no optional element.
    private readonly bool[]? _optional = Marks(optionalIndices, elements?.Count ?? 0);

    /// <summary>The elements, in order.</summary>
    public IReadOnlyList<Expr> Elements { get; } = Frozen(elements);

    /// <summary>
    /// The positions of the optional elements, <c>[?x]</c>, in order and each once: each must be an optional, and is left
    /// out when it has no value. Positions outside the list, given in code, are dropped.
    /// </summary>
    public IReadOnlyList<int> OptionalIndices { get; } = Positions(optionalIndices, elements?.Count ?? 0);

    /// <summary>Whether the element at a position is optional: <c>[?x]</c>. Constant time, so a walk over a list stays linear.</summary>
    /// <param name="index">The element's position.</param>
    /// <returns><c>true</c> when it was written with <c>?</c>.</returns>
    public bool IsOptional(int index) => _optional is { } marks && index >= 0 && index < marks.Length && marks[index];

    private protected override bool Same(Expr other)
        => SameAll(((ListExpr)other).Elements, Elements) && Marked(((ListExpr)other)._optional, _optional);

    private static readonly IReadOnlyList<int> NoPositions = Frozen<int>([]);

    // Most lists have no optional element, so they share one empty list rather than each building their own.
    private static IReadOnlyList<int> Positions(IReadOnlyList<int>? given, int count)
        => Marks(given, count) is { } marks ? Frozen(Enumerable.Range(0, count).Where(i => marks[i])) : NoPositions;

    private static bool[]? Marks(IReadOnlyList<int>? given, int count)
    {
        bool[]? marks = null;
        foreach (var index in given ?? [])
        {
            if (index >= 0 && index < count)
            {
                (marks ??= new bool[count])[index] = true;
            }
        }

        return marks;
    }

    private static bool Marked(bool[]? left, bool[]? right) => left is null ? right is null : right is not null && left.SequenceEqual(right);

    // Stryker disable once Arithmetic,Bitwise : GetHashCode only promises equal trees equal hashes
    private protected override int Hash() => HashAll(Elements, static e => e.GetHashCode()) ^ (_optional is null ? 0 : HashAll(_optional, static m => m ? 1 : 0) * 7);
}

/// <summary>A map, <c>{"a": 1}</c>.</summary>
/// <param name="entries">The entries, in order.</param>
/// <param name="span">Where it is in the source.</param>
public sealed class MapExpr(IReadOnlyList<MapEntry> entries, Span span = default)
    : Expr(span, Deepest(entries ?? []))
{
    /// <inheritdoc/>
    public override ExprKind Kind => ExprKind.Map;

    /// <summary>The entries, in order.</summary>
    public IReadOnlyList<MapEntry> Entries { get; } = Frozen(entries);

    private protected override bool Same(Expr other)
    {
        var entries = ((MapExpr)other).Entries;
        return entries.Count == Entries.Count
            && entries.Zip(Entries, static (a, b) => a.IsOptional == b.IsOptional && a.Key.Equals(b.Key) && a.Value.Equals(b.Value)).All(static same => same);
    }

    // Stryker disable once Arithmetic,Bitwise : GetHashCode only promises equal trees equal hashes
    private protected override int Hash() => HashAll(Entries, static e => unchecked((e.Key.GetHashCode() * 397) ^ e.Value.GetHashCode() ^ (e.IsOptional ? 1 : 0)));
}

/// <summary>One entry of a map: <c>key: value</c>; or, when <see cref="IsOptional"/>, <c>?key: value</c>.</summary>
/// <param name="Key">The key.</param>
/// <param name="Value">The value.</param>
public sealed record MapEntry(Expr Key, Expr Value)
{
    /// <summary>
    /// Whether the entry is optional, <c>{?key: value}</c>, as CEL's optional types allow: its value must be an
    /// optional, and the entry is left out when that has no value.
    /// </summary>
    public bool IsOptional { get; init; }
}

/// <summary>
/// A loop over a list's items or a map's keys, as CEL defines it. Each macro (<c>all</c>, <c>exists</c>,
/// <c>exists_one</c>, <c>map</c>, <c>filter</c>, and the two-variable <c>all</c>, <c>exists</c>, <c>existsOne</c>,
/// <c>transformList</c> and <c>transformMap</c>) expands into one, keeping the call it came from in <see cref="Macro"/>.
/// </summary>
public sealed class ComprehensionExpr : Expr
{
    /// <summary>
    /// A loop with one variable, bound to each item of a list or each key of a map; or, given <paramref name="variable2"/>,
    /// with two: over a list, the index and the item; over a map, the key and the value.
    /// </summary>
    /// <param name="variable">The name bound to each item; in a two-variable loop, to each index or key.</param>
    /// <param name="range">The list or map looped over.</param>
    /// <param name="accumulator">The name of the running result.</param>
    /// <param name="initial">The running result's first value.</param>
    /// <param name="condition">Evaluated before each item; the loop stops when it is <c>false</c>.</param>
    /// <param name="step">The running result's next value, for each item.</param>
    /// <param name="result">The loop's value, from the final running result.</param>
    /// <param name="macro">The macro call this loop came from; it is what the printer writes.</param>
    /// <param name="span">Where it is in the source.</param>
    /// <param name="variable2">The name bound to each item or value in a two-variable loop; empty for a one-variable loop.</param>
    public ComprehensionExpr(
        string variable,
        Expr range,
        string accumulator,
        Expr initial,
        Expr condition,
        Expr step,
        Expr result,
        CallExpr macro,
        Span span = default,
        string variable2 = "")
        : base(span, Deepest(range, initial, condition, step, result, macro))
    {
        Variable = variable ?? string.Empty;
        Variable2 = variable2 ?? string.Empty;
        Range = range;
        Accumulator = accumulator ?? string.Empty;
        Initial = initial;
        Condition = condition;
        Step = step;
        Result = result;
        Macro = macro;
    }

    /// <inheritdoc/>
    public override ExprKind Kind => ExprKind.Comprehension;

    /// <summary>The name bound to each item; in a two-variable loop, to each index or key.</summary>
    public string Variable { get; }

    /// <summary>In a two-variable loop, the name bound to each item or value; empty in a one-variable loop.</summary>
    public string Variable2 { get; }

    /// <summary>The list or map looped over.</summary>
    public Expr Range { get; }

    /// <summary>The name of the running result.</summary>
    public string Accumulator { get; }

    /// <summary>The running result's first value.</summary>
    public Expr Initial { get; }

    /// <summary>Evaluated before each item; the loop stops when it is <c>false</c>.</summary>
    public Expr Condition { get; }

    /// <summary>The running result's next value, for each item.</summary>
    public Expr Step { get; }

    /// <summary>The loop's value, from the final running result.</summary>
    public Expr Result { get; }

    /// <summary>The macro call this loop came from.</summary>
    public CallExpr Macro { get; }

    private protected override bool Same(Expr other)
        => other is ComprehensionExpr c
            && string.Equals(c.Variable, Variable, StringComparison.Ordinal)
            && string.Equals(c.Variable2, Variable2, StringComparison.Ordinal)
            && string.Equals(c.Accumulator, Accumulator, StringComparison.Ordinal)
            && c.Range.Equals(Range) && c.Initial.Equals(Initial) && c.Condition.Equals(Condition)
            && c.Step.Equals(Step) && c.Result.Equals(Result) && c.Macro.Equals(Macro);

    private protected override int Hash() => Macro.GetHashCode();
}

/// <summary>
/// A lambda, <c>x => x + 1</c>, <c>(a, b) => a + b</c> or <c>() => Ok</c>. Strict CEL has none: only the spec surface
/// (Proofmark.Scenarios) reads one, as a call argument or as a definition's value; the tree holds it so both share one IR.
/// </summary>
/// <param name="parameters">The parameter names.</param>
/// <param name="body">The body.</param>
/// <param name="span">Where it is in the source.</param>
public sealed class LambdaExpr(IReadOnlyList<string> parameters, Expr body, Span span = default) : Expr(span, Deepest(body))
{
    /// <inheritdoc/>
    public override ExprKind Kind => ExprKind.Lambda;

    /// <summary>The parameter names.</summary>
    public IReadOnlyList<string> Parameters { get; } = FrozenNames(parameters);

    /// <summary>The body.</summary>
    public Expr Body { get; } = body;

    private protected override bool Same(Expr other)
        => other is LambdaExpr l && l.Parameters.SequenceEqual(Parameters, StringComparer.Ordinal) && l.Body.Equals(Body);

    // Stryker disable once Bitwise : GetHashCode only promises equal trees equal hashes
    private protected override int Hash() => HashAll(Parameters, StringComparer.Ordinal.GetHashCode) ^ Body.GetHashCode();
}

/// <summary>The function names that operators are calls of, as CEL names them.</summary>
public static class Operators
{
    /// <summary><c>a + b</c>.</summary>
    public const string Add = "_+_";

    /// <summary><c>a - b</c>.</summary>
    public const string Subtract = "_-_";

    /// <summary><c>a * b</c>.</summary>
    public const string Multiply = "_*_";

    /// <summary><c>a / b</c>.</summary>
    public const string Divide = "_/_";

    /// <summary><c>a % b</c>.</summary>
    public const string Remainder = "_%_";

    /// <summary><c>-a</c>.</summary>
    public const string Negate = "-_";

    /// <summary><c>!a</c>.</summary>
    public const string Not = "!_";

    /// <summary><c>a == b</c>.</summary>
    public const string Equal = "_==_";

    /// <summary><c>a != b</c>.</summary>
    public const string NotEqual = "_!=_";

    /// <summary><c>a &lt; b</c>.</summary>
    public const string Less = "_<_";

    /// <summary><c>a &lt;= b</c>.</summary>
    public const string LessOrEqual = "_<=_";

    /// <summary><c>a &gt; b</c>.</summary>
    public const string Greater = "_>_";

    /// <summary><c>a &gt;= b</c>.</summary>
    public const string GreaterOrEqual = "_>=_";

    /// <summary><c>a &amp;&amp; b</c>.</summary>
    public const string And = "_&&_";

    /// <summary><c>a || b</c>.</summary>
    public const string Or = "_||_";

    /// <summary><c>c ? a : b</c>.</summary>
    public const string Conditional = "_?_:_";

    /// <summary><c>a[b]</c>.</summary>
    public const string Index = "_[_]";

    /// <summary><c>a.?b</c>, CEL's optional selection: its second argument is the field name, as a string literal.</summary>
    public const string OptionalSelect = "_?._";

    /// <summary><c>a[?b]</c>, CEL's optional index.</summary>
    public const string OptionalIndex = "_[?_]";

    /// <summary><c>a in b</c>.</summary>
    public const string In = "@in";

    /// <summary>The loop condition of <c>all</c> and <c>exists</c>: anything but <c>false</c>.</summary>
    public const string NotStrictlyFalse = "@not_strictly_false";
}
