using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>The type of a checked expression, or why it doesn't fit its shape, as the <see cref="Checker"/> gives it.</summary>
public sealed record CheckResult
{
    internal CheckResult(ExprType type, IReadOnlyList<Diagnostic> diagnostics)
    {
        Type = type;
        Diagnostics = Frozen.Copy(diagnostics);
    }

    /// <summary>The expression's type; <see cref="ExprType.Error"/> when it failed to check.</summary>
    public ExprType Type { get; }

    /// <summary>Why it doesn't fit; empty when it checked.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Whether the expression checked.</summary>
    public bool Succeeded => Diagnostics.Count == 0;
}

/// <summary>
/// Resolves names against a shape and reports type errors before anything runs. Numbers of different kinds never
/// mix in a literal expression (<c>1 + 1.0</c>, <c>1 == 1.0</c>), though at run time equality compares them by value.
/// </summary>
/// <example>
/// <code>
/// Checker.Check(Parser.Parse("'a' + 1"), Shape.Empty).Diagnostics[0].ToString()
///     ──▶ "PM0202 '+' can't add a string and an int; convert one with string() or int()"
/// Checker.Check(Parser.Parse("[1, 2].map(x, x * 2)"), Shape.Empty).Type ──▶ list(int)
/// </code>
/// </example>
public static class Checker
{
    /// <summary>Checks a parsed expression; a refused parse gives its own diagnostics back.</summary>
    /// <param name="parsed">The parse result.</param>
    /// <param name="shape">What the names mean.</param>
    /// <returns>The type, or the diagnostics.</returns>
    public static CheckResult Check(ParseResult parsed, IShape shape) => Check(parsed, shape, string.Empty);

    /// <summary>
    /// Checks a parsed expression whose names resolve in a container, as CEL resolves them: in <c>com.example</c> the
    /// name <c>y</c> is the variable <c>com.example.y</c> if declared, otherwise <c>com.y</c>, otherwise <c>y</c>.
    /// </summary>
    /// <param name="parsed">The parse result.</param>
    /// <param name="shape">What the names mean; contained variables are declared by their full names.</param>
    /// <param name="container">The dotted namespace names resolve in; empty for none.</param>
    /// <returns>The type, or the diagnostics.</returns>
    public static CheckResult Check(ParseResult parsed, IShape shape, string container)
        => parsed?.Expression is { } expression
            ? Check(expression, parsed.Source, shape, container)
            : new CheckResult(ExprType.Error, parsed?.Diagnostics ?? []);

    /// <summary>Checks a tree whose spans point into a source.</summary>
    /// <param name="expression">The tree.</param>
    /// <param name="source">The text the tree's spans point into.</param>
    /// <param name="shape">What the names mean.</param>
    /// <returns>The type, or the diagnostics.</returns>
    public static CheckResult Check(Expr expression, Source source, IShape shape) => Check(expression, source, shape, string.Empty);

    private static CheckResult Check(Expr expression, Source source, IShape shape, string container)
    {
        var walker = new Walker(source ?? new Source(string.Empty), shape ?? Shape.Empty, container ?? string.Empty);
        var type = Types.Settled(walker.Type(expression));
        return new CheckResult(walker.Diagnostics.Count == 0 ? type : ExprType.Error, walker.Diagnostics);
    }

    private sealed class Walker(Source source, IShape shape, string container)
    {
        private readonly List<Dictionary<string, ExprType>> _scopes = [];

        public List<Diagnostic> Diagnostics { get; } = [];

        public ExprType Type(Expr expression) => expression switch
        {
            ConstantExpr c => TypeRules.Literal(c.Value),
            IdentifierExpr i => Name(i),
            SelectExpr s => Select(s),
            ListExpr l => List(l),
            MapExpr m => Map(m),
            ComprehensionExpr c => Comprehension(c),
            CallExpr c => Call(c),
            _ => Report(TypeErrors.Lambda(source, expression.Span)),
        };

        // Whether the shape declares any dotted name; without one (or a container) no selection can name a variable.
        private bool? _dotted;

        /// <summary>
        /// The type of the variable or type a dotted selection names (see <see cref="QualifiedNames"/>), or <c>null</c>.
        /// The name is spelled only when a container, a dotted variable or a dotted type name could match it.
        /// </summary>
        private ExprType? Qualified(SelectExpr select)
        {
            if (QualifiedNames.Root(select) is not { } root || Local(root)
                || !(container.Length > 0 || Denotations.StartsDotted(root) || (_dotted ??= QualifiedNames.AnyDotted(shape.VariableNames))))
            {
                return null;
            }

            var name = QualifiedNames.Of(select, root);
            return QualifiedNames.Resolve(name, container, shape.Variable) ?? (Denotations.Of(name) is { } denoted ? ExprType.TypeOf(denoted) : null);
        }

        private bool Local(string name)
        {
            if (QualifiedNames.Rooted(name))
            {
                return false;
            }

            foreach (var scope in _scopes)
            {
                if (scope.ContainsKey(name))
                {
                    return true;
                }
            }

            return false;
        }

        private ExprType Name(IdentifierExpr identifier)
        {
            for (var i = _scopes.Count - 1; i >= 0 && !QualifiedNames.Rooted(identifier.Name); i--)
            {
                if (_scopes[i].TryGetValue(identifier.Name, out var bound))
                {
                    return bound;
                }
            }

            var declared = container.Length == 0 && !QualifiedNames.Rooted(identifier.Name)
                ? shape.Variable(identifier.Name)
                : QualifiedNames.Resolve(identifier.Name, container, shape.Variable);
            return declared ?? (Denotations.Of(identifier.Name) is { } denoted ? ExprType.TypeOf(denoted) : null) ?? Report(TypeErrors.Undeclared(source, identifier, shape.VariableNames));
        }

        private ExprType Select(SelectExpr select)
        {
            if (Qualified(select) is { } named)
            {
                return named;
            }

            var operand = Type(select.Operand);
            var field = TypeRules.Field(operand) ?? Report(TypeErrors.Fieldless(source, select, operand));
            return select.IsTest && field.Kind != TypeKind.Error ? ExprType.Bool : field;
        }

        private ExprType List(ListExpr list)
        {
            var elements = new List<ExprType>(list.Elements.Count);
            for (var i = 0; i < list.Elements.Count; i++)
            {
                var element = Type(list.Elements[i]);
                elements.Add(list.IsOptional(i) ? Unwrapped(list.Elements[i], element) : element);
            }

            // An empty literal's element type stays open until something constrains it, as in CEL: [] + [1] is a list of ints.
            return elements.Count == 0 ? ExprType.ListOf(ExprType.Open) : TypeRules.List(elements);
        }

        /// <summary>The type an optional element or entry value holds: <c>[?x]</c> needs <c>x</c> to be an optional.</summary>
        private ExprType Unwrapped(Expr optional, ExprType type)
            => TypeRules.Unwrapped(type) ?? Report(TypeErrors.NotOptional(source, optional, type));

        private ExprType Map(MapExpr map)
        {
            var keys = new List<ExprType>();
            var values = new List<ExprType>();
            foreach (var entry in map.Entries)
            {
                var k = Type(entry.Key);
                if (!TypeRules.IsKey(k))
                {
                    _ = Report(TypeErrors.KeyType(source, entry.Key, k));
                }

                keys.Add(k);
                var value = Type(entry.Value);
                values.Add(entry.IsOptional ? Unwrapped(entry.Value, value) : value);
            }

            return keys.Count == 0 ? ExprType.MapOf(ExprType.Open, ExprType.Open) : TypeRules.Map(keys, values);
        }

        private ExprType Comprehension(ComprehensionExpr loop)
        {
            var macro = loop.Macro.Function;
            var range = Type(loop.Range);
            if (Optionals.IsMacro(macro))
            {
                return OptionalMacro(loop, range);
            }

            var two = loop.Variable2.Length > 0;
            var scope = new Dictionary<string, ExprType>(StringComparer.Ordinal);
            if (two)
            {
                var (key, value) = MacroRules.Pair(range) ?? (Report(TypeErrors.Range(source, loop.Range, macro, range)), ExprType.Error);
                scope[loop.Variable] = key;
                scope[loop.Variable2] = value;
            }
            else
            {
                scope[loop.Variable] = MacroRules.Item(range) ?? Report(TypeErrors.Range(source, loop.Range, macro, range));
            }

            var item = scope[loop.Variable];
            _scopes.Add(scope);

            // The macro's own arguments, after its variables: a condition, a transform, or a filter and a transform.
            var arguments = loop.Macro.Arguments;
            var first = two ? 2 : 1;
            var result = macro switch
            {
                "all" or "exists" or "exists_one" or "existsOne" or "filter" => Condition(arguments[first], macro, MacroRules.Result(macro, item, null)!),
                "map" or "transformList" or "transformMap" when arguments.Count == first + 2
                    => Condition(arguments[first], macro, MacroRules.Result(macro, item, Type(arguments[first + 1]))!),
                // Stryker disable once String : without this arm the general loop check gives the same list type
                "map" or "transformList" or "transformMap" => MacroRules.Result(macro, item, Type(arguments[first]))!,
                _ => Loop(loop),
            };
            _scopes.RemoveAt(_scopes.Count - 1);
            return result;
        }

        /// <summary><c>o.optMap(v, t)</c> or <c>o.optFlatMap(v, t)</c>: <c>v</c> is the optional's value while <c>t</c> is checked.</summary>
        private ExprType OptionalMacro(ComprehensionExpr loop, ExprType range)
        {
            var macro = loop.Macro.Function;
            var value = TypeRules.Unwrapped(range) ?? Report(TypeErrors.OptionalRange(source, loop.Range, macro, range));
            _scopes.Add(new(StringComparer.Ordinal) { [loop.Variable] = value });
            var transform = Type(loop.Macro.Arguments[1]);
            _scopes.RemoveAt(_scopes.Count - 1);
            if (value.Kind == TypeKind.Error || transform.Kind == TypeKind.Error)
            {
                return ExprType.Error;
            }

            return macro == "optFlatMap" && TypeRules.Unwrapped(transform) is null
                ? Report(TypeErrors.FlatTransform(source, loop.Macro.Arguments[1], transform))
                : MacroRules.Result(macro, value, transform)!;
        }

        /// <summary>A comprehension built in code rather than by a macro: checked node by node.</summary>
        private ExprType Loop(ComprehensionExpr loop)
        {
            var accumulator = Type(loop.Initial);
            _scopes.Add(new(StringComparer.Ordinal) { [loop.Accumulator] = accumulator });
            Bool(loop.Condition, "the loop condition");
            var step = Type(loop.Step);
            _scopes[_scopes.Count - 1][loop.Accumulator] = Types.Join(accumulator, step);
            var result = Type(loop.Result);
            _scopes.RemoveAt(_scopes.Count - 1);
            return result;
        }

        private ExprType Condition(Expr condition, string macro, ExprType result)
        {
            var type = Type(condition);
            return TypeRules.IsCondition(type) ? result : Report(TypeErrors.MacroCondition(source, condition, macro, type));
        }

        private void Bool(Expr expression, string what)
        {
            var type = Type(expression);
            if (!TypeRules.IsCondition(type))
            {
                _ = Report(TypeErrors.NotBool(source, expression, what, type));
            }
        }

        private ExprType Call(CallExpr call)
        {
            if (Optionals.Qualified(call) is { } qualified)
            {
                return Call(qualified);
            }

            var args = call.Arguments;

            // An operator is one only as the parser builds it: no receiver and no named arguments.
            var plain = call.Target is null && call.Names.Count == 0;
            switch (call.Function)
            {
                case Operators.And or Operators.Or when plain && args.Count == 2:
                    var symbol = call.Function == Operators.And ? "'&&'" : "'||'";
                    Bool(args[0], $"the left side of {symbol}");
                    Bool(args[1], $"the right side of {symbol}");
                    return ExprType.Bool;
                case Operators.Not or Operators.NotStrictlyFalse when plain && args.Count == 1:
                    Bool(args[0], "the operand of '!'");
                    return ExprType.Bool;
                case Operators.Conditional when plain && args.Count == 3:
                    Bool(args[0], "the condition of '?'");
                    return Branches(call, Type(args[1]), Type(args[2]));
                case Operators.Equal or Operators.NotEqual when plain && args.Count == 2:
                    return Equality(call, Type(args[0]), Type(args[1]));
                case Operators.OptionalSelect when plain && args.Count == 2 && args[1] is ConstantExpr { Value: StringValue field }:
                    var operand = Type(args[0]);
                    return TypeRules.OptionalField(operand) ?? Report(TypeErrors.OptionalFieldless(source, call, field.Text, operand));
            }

            var target = call.Target is null ? null : Type(call.Target);
            var types = new List<ExprType?>(args.Count);
            foreach (var arg in args)
            {
                types.Add(arg is LambdaExpr ? null : Type(arg));
            }

            if (target?.Kind == TypeKind.Error || types.Any(static t => t?.Kind == TypeKind.Error))
            {
                return ExprType.Error;
            }

            var overloads = new List<FunctionOverload>();
            Overloads(overloads, OperatorRules.Overloads(call.Function), global: target is null);
            Overloads(overloads, shape.Functions(call.Function), global: target is null);
            if (overloads.Count == 0)
            {
                return Report(TypeErrors.Unknown(source, call, target));
            }

            // One set of bindings for the call, emptied for each overload tried; a nested call has its own.
            var bindings = new Dictionary<string, ExprType>(StringComparer.Ordinal);
            foreach (var overload in overloads)
            {
                bindings.Clear();
                if (Order(overload, call) is { } order && Match(overload, target, args, types, order, bindings) is { } result)
                {
                    return result;
                }
            }

            return Report(Operator(call, target, types) ?? TypeErrors.NoOverload(source, call, target, types, overloads));
        }

        /// <summary>Adds the overloads called the same way as the call: as a function, or on a receiver.</summary>
        private static void Overloads(List<FunctionOverload> overloads, IReadOnlyList<FunctionOverload> candidates, bool global)
        {
            foreach (var overload in candidates)
            {
                if ((overload.Receiver is null) == global)
                {
                    overloads.Add(overload);
                }
            }
        }

        /// <summary>
        /// The operator-specific message for an operator call that fits no overload; an operator with a receiver or
        /// the wrong number of operands (only possible in a tree built in code) gets the plain function message.
        /// </summary>
        private Diagnostic? Operator(CallExpr call, ExprType? target, List<ExprType?> types)
        {
            if (target is not null || call.Names.Count > 0 || types.Count != (call.Function == Operators.Negate ? 1 : 2))
            {
                return null;
            }

            var symbol = call.Function switch
            {
                Operators.Add => "+",
                Operators.Subtract => "-",
                Operators.Multiply => "*",
                Operators.Divide => "/",
                Operators.Remainder => "%",
                Operators.Less => "<",
                Operators.LessOrEqual => "<=",
                Operators.Greater => ">",
                Operators.GreaterOrEqual => ">=",
                Operators.In => "in",
                _ => null,
            };
            return call.Function switch
            {
                Operators.Negate => TypeErrors.Negate(source, call, types[0]!),
                Operators.Index or Operators.OptionalIndex => TypeErrors.Index(source, call, types[0]!, types[1]!),
                _ => symbol is null ? null : TypeErrors.Binary(source, call, symbol, types[0]!, types[1]!),
            };
        }

        /// <summary>
        /// Which argument goes to each parameter: positional ones in order, then named ones to the parameter of that
        /// name, as C# binds them; <c>null</c> when the counts differ or a name has no parameter that is still free.
        /// </summary>
        private static int[]? Order(FunctionOverload overload, CallExpr call)
        {
            var count = call.Arguments.Count;
            if (overload.Parameters.Count != count || (call.Names.Count > 0 && overload.ParameterNames.Count != count))
            {
                return null;
            }

            if (call.Names.Count == 0)
            {
                return [];
            }

            var order = Enumerable.Range(0, count).ToArray();
            var firstNamed = count - call.Names.Count;
            var taken = Enumerable.Range(0, count).Select(p => p < firstNamed).ToArray();
            for (var k = 0; k < call.Names.Count; k++)
            {
                var parameter = IndexOf(overload.ParameterNames, call.Names[k]);
                if (parameter < 0 || taken[parameter])
                {
                    return null;
                }

                taken[parameter] = true;
                order[parameter] = firstNamed + k;
            }

            return order;
        }

        private static int IndexOf(IReadOnlyList<string> names, string name)
        {
            for (var i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>The result of an overload that fits, its parameter <c>p</c> taking argument <c>order[p]</c>, or <c>null</c>.</summary>
        private ExprType? Match(FunctionOverload overload, ExprType? target, IReadOnlyList<Expr> args, List<ExprType?> types, int[] order, Dictionary<string, ExprType> bindings)
        {
            if (!OperatorRules.Fits(overload, target, types, order, bindings))
            {
                return null;
            }

            for (var i = 0; i < args.Count; i++)
            {
                var argument = order.Length == 0 ? args[i] : args[order[i]];
                if (argument is LambdaExpr lambda && !Lambda(lambda, Types.Substitute(overload.Parameters[i], bindings, keepUnbound: true), bindings))
                {
                    return null;
                }
            }

            // A parameter nothing bound (optional.none()'s) stays open while the walk goes on, and is settled at the end.
            return Types.Substitute(overload.Result, bindings, open: true);
        }

        /// <summary>
        /// Whether a lambda fits a function parameter. Its body is checked without reporting: a body that doesn't check
        /// means the overload doesn't fit, and the call reports that once.
        /// </summary>
        private bool Lambda(LambdaExpr lambda, ExprType function, Dictionary<string, ExprType> bindings)
        {
            if (function.Kind != TypeKind.Function || function.Arguments.Count - 1 != lambda.Parameters.Count)
            {
                return false;
            }

            var scope = new Dictionary<string, ExprType>(StringComparer.Ordinal);
            for (var i = 0; i < lambda.Parameters.Count; i++)
            {
                scope[lambda.Parameters[i]] = function.Arguments[i].Kind == TypeKind.Parameter ? ExprType.Dyn : function.Arguments[i];
            }

            _scopes.Add(scope);
            var before = Diagnostics.Count;
            var body = Type(lambda.Body);
            var clean = Diagnostics.Count == before;
            while (Diagnostics.Count > before)
            {
                Diagnostics.RemoveAt(Diagnostics.Count - 1);
            }
            var fits = clean && Types.Fits(body, function.Arguments[function.Arguments.Count - 1], bindings);
            _scopes.RemoveAt(_scopes.Count - 1);
            return fits;
        }

        private ExprType Branches(CallExpr call, ExprType whenTrue, ExprType whenFalse)
            => TypeRules.Branches(whenTrue, whenFalse) ?? Report(TypeErrors.Branches(source, call, whenTrue, whenFalse));

        private ExprType Equality(CallExpr call, ExprType left, ExprType right)
            => TypeRules.Equality(left, right) ?? Report(TypeErrors.Equality(source, call, left, right));

        private ExprType Report(Diagnostic diagnostic)
        {
            Diagnostics.Add(diagnostic);
            return ExprType.Error;
        }
    }
}
