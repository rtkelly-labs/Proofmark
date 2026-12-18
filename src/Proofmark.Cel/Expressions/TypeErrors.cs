using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>The checker's diagnostics (PM02xx).</summary>
internal static class TypeErrors
{
    public const string UndeclaredName = "PM0201";
    public const string BinaryMismatch = "PM0202";
    public const string UnknownFunction = "PM0203";
    public const string NoMatch = "PM0204";
    public const string NeedsBool = "PM0205";
    public const string NoFields = "PM0206";
    public const string BadIndex = "PM0207";
    public const string MixedNumbers = "PM0208";
    public const string NeverEqual = "PM0209";
    public const string BranchMismatch = "PM0210";
    public const string BadKey = "PM0211";
    public const string BadRange = "PM0212";
    public const string MacroBool = "PM0213";
    public const string BadNegation = "PM0214";
    public const string NeedsOptional = "PM0215";
    public const string OptionalMacroRange = "PM0216";
    public const string FlatMapTransform = "PM0217";

    /// <summary>The most names a message lists before it says how many more there are.</summary>
    private const int ListLimit = 10;

    public static Diagnostic Undeclared(Source source, IdentifierExpr identifier, IEnumerable<string> names)
    {
        var all = names.ToList();
        var listed = all.Count == 0
            ? "nothing is declared here"
            : "the names are: " + string.Join(", ", all.Take(ListLimit)) + (all.Count > ListLimit ? $" and {all.Count - ListLimit} more" : string.Empty);
        return new(UndeclaredName, $"'{Quoting.Bounded(identifier.Name)}' isn't declared; {listed}", source, identifier.Span);
    }

    public static Diagnostic Binary(Source source, CallExpr call, string symbol, ExprType left, ExprType right)
        => new(BinaryMismatch, Wording.Binary(symbol, left.Describe(), right.Describe(), left.Conversion(), right.Conversion()), source, OperatorSpan(call));

    public static Diagnostic Negate(Source source, CallExpr call, ExprType operand)
        => new(BadNegation, $"'-' can't negate {operand.Describe()}", source, call.Span);

    public static Diagnostic Unknown(Source source, CallExpr call, ExprType? target)
        => new(UnknownFunction, target is null || target.Kind == TypeKind.Dyn
            ? $"there is no function '{Quoting.Bounded(call.Function)}'"
            : $"{target.Describe()} has no function '{Quoting.Bounded(call.Function)}'", source, call.Span);

    public static Diagnostic NoOverload(Source source, CallExpr call, ExprType? target, IReadOnlyList<ExprType?> types, IReadOnlyList<FunctionOverload> overloads)
    {
        var on = target is null ? string.Empty : $" on {target.Describe()}";
        var takes = overloads.Select(static o => Arguments(o.Parameters, o.Named)).Distinct(StringComparer.Ordinal).ToList();
        var shown = takes.Take(ListLimit).ToList();
        var alternatives = shown.Count == 1
            ? shown[0]
            : string.Join(", ", shown.Take(shown.Count - 1)) + " or " + shown[shown.Count - 1];
        var more = takes.Count > ListLimit ? $" and {takes.Count - ListLimit} more" : string.Empty;
        var firstNamed = types.Count - call.Names.Count;
        var given = Arguments(types, i => i < firstNamed ? string.Empty : Quoting.Bounded(call.Names[i - firstNamed]) + ": ");
        return new(NoMatch, $"{Quoting.Bounded(call.Function)}(){on} can't take {given}; it takes {alternatives}{more}", source, call.Span);
    }

    public static Diagnostic NotBool(Source source, Expr expression, string what, ExprType type)
        => new(NeedsBool, $"{what} must be a bool, but it is {type.Describe()}", source, expression.Span);

    public static Diagnostic Fieldless(Source source, SelectExpr select, ExprType operand)
        => new(NoFields, $"'.{Quoting.Bounded(select.Field)}' needs a map, but got {operand.Describe()}", source, select.Span);

    public static Diagnostic OptionalFieldless(Source source, CallExpr select, string field, ExprType operand)
        => new(NoFields, $"'.?{Quoting.Bounded(field)}' needs a map, but got {operand.Describe()}", source, select.Span);

    public static Diagnostic NotOptional(Source source, Expr value, ExprType type)
        => new(NeedsOptional, $"'?' marks an optional element, so it needs an optional, but this one is {type.Describe()}; drop the '?', or write optional.of(x)", source, value.Span);

    public static Diagnostic OptionalRange(Source source, Expr range, string macro, ExprType type)
        => new(OptionalMacroRange, $"{macro}() works on an optional, but got {type.Describe()}", source, range.Span);

    public static Diagnostic FlatTransform(Source source, Expr transform, ExprType type)
        => new(FlatMapTransform, $"optFlatMap() needs a transform that gives an optional, but it gives {type.Describe()}; use optMap() for a plain value", source, transform.Span);

    public static Diagnostic Index(Source source, CallExpr call, ExprType container, ExprType index) => new(BadIndex, container.Kind switch
    {
        TypeKind.List => $"a list index must be an int, but it is {index.Describe()}",
        TypeKind.Map => $"the map's key must be {container.Arguments[0].Describe()}, but the index is {index.Describe()}",
        _ => $"'[]' can't index {container.Describe()}; it indexes a list or a map",
    }, source, call.Span);

    public static Diagnostic Equality(Source source, CallExpr call, ExprType left, ExprType right)
    {
        var symbol = call.Function == Operators.Equal ? "==" : "!=";
        var numeric = left.Conversion() is "int" or "uint" or "double" && right.Conversion() is "int" or "uint" or "double";
        if (!numeric)
        {
            return new(NeverEqual, $"'{symbol}' compares {left.Describe()} with {right.Describe()}, which are never equal", source, OperatorSpan(call));
        }

        var rewritten = Rewrite(call, right) ?? Rewrite(call, left);
        var hint = rewritten is null
            ? $"convert one with {left.Conversion()}() or {right.Conversion()}()"
            : $"write {Quoting.Bounded(rewritten.Value.Text)}, or convert with {rewritten.Value.Conversion}()";
        return new(MixedNumbers, $"'{symbol}' compares {left.Describe()} with {right.Describe()}; {hint}", source, OperatorSpan(call));
    }

    public static Diagnostic Branches(Source source, CallExpr call, ExprType whenTrue, ExprType whenFalse)
        => new(BranchMismatch, $"the branches of '?' give {whenTrue.Describe()} and {whenFalse.Describe()}; make them the same type", source, call.Span);

    public static Diagnostic KeyType(Source source, Expr key, ExprType type)
        => new(BadKey, $"a map key must be an int, uint, bool or string, but this one is {type.Describe()}", source, key.Span);

    public static Diagnostic Range(Source source, Expr range, string macro, ExprType type)
        => new(BadRange, $"{macro}() ranges over a list or a map, but got {type.Describe()}", source, range.Span);

    public static Diagnostic MacroCondition(Source source, Expr condition, string macro, ExprType type)
        => new(MacroBool, $"{macro}() needs a bool condition, but it is {type.Describe()}", source, condition.Span);

    public static Diagnostic Lambda(Source source, Span span)
        => SyntaxErrors.Lambda(source, span);

    /// <summary>Argument or parameter types as a message lists them, each after its name, if it has one.</summary>
    private static string Arguments(IReadOnlyList<ExprType?> types, Func<int, string> name)
    {
        var each = types.Select((t, i) => name(i) + (t?.Describe() ?? "a lambda")).ToList();
        return each.Count switch
        {
            0 => "nothing",
            1 => each[0],
            _ => "(" + string.Join(", ", each) + ")",
        };
    }

    /// <summary>
    /// The comparison rewritten with a number literal on one side changed to the other side's kind, as in
    /// <c>1 == 1.0</c> becoming <c>1.0 == 1.0</c>; or <c>null</c> when no literal can change.
    /// </summary>
    private static (string Text, string Conversion)? Rewrite(CallExpr call, ExprType wanted)
    {
        for (var i = 0; i < 2; i++)
        {
            if (call.Arguments[i] is ConstantExpr literal && Convert(literal.Value, wanted.Kind) is { } converted)
            {
                var args = call.Arguments.Select((a, at) => at == i ? new ConstantExpr(converted) : a).ToList();
                return (Printer.Print(new CallExpr(null, call.Function, args)), wanted.Conversion()!);
            }
        }

        return null;
    }

    private static Value? Convert(Value value, TypeKind kind) => (value, kind) switch
    {
        (IntValue i, TypeKind.Double) => Value.Of((double)i.Number),
        (UintValue u, TypeKind.Double) => Value.Of((double)u.Number),
        (IntValue i, TypeKind.Uint) when i.Number >= 0 => Value.Of((ulong)i.Number),
        (UintValue u, TypeKind.Int) when u.Number <= long.MaxValue => Value.Of((long)u.Number),
        _ => null,
    };

    /// <summary>Where an operator's symbol is, as the parser recorded it; the whole call for a tree built in code.</summary>
    private static Span OperatorSpan(CallExpr call) => call.OperatorSpan.Length > 0 ? call.OperatorSpan : call.Span;
}
