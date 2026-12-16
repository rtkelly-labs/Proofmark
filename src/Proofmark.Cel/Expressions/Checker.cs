using Proofmark.Values;

namespace Proofmark.Expressions;

/// <summary>The type of a checked expression, or why it doesn't fit its shape, as the <see cref="Checker"/> gives it.</summary>
public sealed record CheckResult
{
    internal CheckResult(ExprType type, IReadOnlyList<Diagnostic> diagnostics)
    {
        Type = type;
        Diagnostics = diagnostics;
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
    public static CheckResult Check(ParseResult parsed, IShape shape)
        => parsed?.Expression is { } expression
            ? Check(expression, parsed.Source, shape)
            : new CheckResult(ExprType.Error, parsed?.Diagnostics ?? []);

    /// <summary>Checks a tree whose spans point into a source.</summary>
    /// <param name="expression">The tree.</param>
    /// <param name="source">The text the tree's spans point into.</param>
    /// <param name="shape">What the names mean.</param>
    /// <returns>The type, or the diagnostics.</returns>
    public static CheckResult Check(Expr expression, Source source, IShape shape)
    {
        var walker = new Walker(source ?? new Source(string.Empty), shape ?? Shape.Empty);
        var type = walker.Type(expression);
        return new CheckResult(walker.Diagnostics.Count == 0 ? type : ExprType.Error, walker.Diagnostics);
    }

    private sealed class Walker(Source source, IShape shape)
    {
        private readonly List<Dictionary<string, ExprType>> _scopes = [];
        private int _silent;

        public List<Diagnostic> Diagnostics { get; } = [];

        public ExprType Type(Expr expression) => expression switch
        {
            ConstantExpr c => Constant(c.Value),
            IdentifierExpr i => Name(i),
            SelectExpr s => Select(s),
            ListExpr l => List(l),
            MapExpr m => Map(m),
            ComprehensionExpr c => Comprehension(c),
            CallExpr c => Call(c),
            _ => Report(TypeErrors.Lambda(source, expression.Span)),
        };

        private static ExprType Constant(Value value) => value.Kind switch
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
            _ => ExprType.Error,
        };

        private ExprType Name(IdentifierExpr identifier)
        {
            for (var i = _scopes.Count - 1; i >= 0; i--)
            {
                if (_scopes[i].TryGetValue(identifier.Name, out var bound))
                {
                    return bound;
                }
            }

            return shape.Variable(identifier.Name) ?? Report(TypeErrors.Undeclared(source, identifier, shape.VariableNames));
        }

        private ExprType Select(SelectExpr select)
        {
            var operand = Type(select.Operand);
            var field = operand.Kind switch
            {
                TypeKind.Error or TypeKind.Dyn => operand,
                TypeKind.Map when operand.Arguments[0].Kind is TypeKind.String or TypeKind.Dyn => operand.Arguments[1],
                _ => Report(TypeErrors.Fieldless(source, select, operand)),
            };
            return select.IsTest && field.Kind != TypeKind.Error ? ExprType.Bool : field;
        }

        private ExprType List(ListExpr list)
            => ExprType.ListOf(Types.JoinAll([.. list.Elements.Select(Type)]));

        private ExprType Map(MapExpr map)
        {
            var keys = new List<ExprType>();
            var values = new List<ExprType>();
            foreach (var entry in map.Entries)
            {
                var k = Type(entry.Key);
                if (k.Kind is not (TypeKind.Int or TypeKind.Uint or TypeKind.Bool or TypeKind.String or TypeKind.Dyn or TypeKind.Error))
                {
                    Report(TypeErrors.KeyType(source, entry.Key, k));
                }

                keys.Add(k);
                values.Add(Type(entry.Value));
            }

            return ExprType.MapOf(Types.JoinAll(keys), Types.JoinAll(values));
        }

        private ExprType Comprehension(ComprehensionExpr loop)
        {
            var macro = loop.Macro.Function;
            var range = Type(loop.Range);
            var item = range.Kind switch
            {
                TypeKind.List => range.Arguments[0],
                TypeKind.Map => range.Arguments[0],
                TypeKind.Dyn or TypeKind.Error => range,
                _ => Report(TypeErrors.Range(source, loop.Range, macro, range)),
            };

            _scopes.Add(new(StringComparer.Ordinal) { [loop.Variable] = item });
            var arguments = loop.Macro.Arguments;
            var result = macro switch
            {
                "all" or "exists" or "exists_one" => Condition(arguments[1], macro, ExprType.Bool),
                "filter" => Condition(arguments[1], macro, ExprType.ListOf(item)),
                "map" when arguments.Count == 3 => Condition(arguments[1], macro, ExprType.ListOf(Type(arguments[2]))),
                "map" => ExprType.ListOf(Type(arguments[1])),
                _ => Loop(loop),
            };
            _scopes.RemoveAt(_scopes.Count - 1);
            return result;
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
            return type.Kind is TypeKind.Bool or TypeKind.Dyn or TypeKind.Error ? result : Report(TypeErrors.MacroCondition(source, condition, macro, type));
        }

        private void Bool(Expr expression, string what)
        {
            var type = Type(expression);
            if (type.Kind is not (TypeKind.Bool or TypeKind.Dyn or TypeKind.Error))
            {
                Report(TypeErrors.NotBool(source, expression, what, type));
            }
        }

        private ExprType Call(CallExpr call)
        {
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
            }

            var target = call.Target is null ? null : Type(call.Target);
            var types = args.Select(a => a is LambdaExpr ? null : Type(a)).ToList();
            if (target?.Kind == TypeKind.Error || types.Any(static t => t?.Kind == TypeKind.Error))
            {
                return ExprType.Error;
            }

            var overloads = Builtins.Of(call.Function).Concat(shape.Functions(call.Function))
                .Where(o => (o.Receiver is null) == (target is null))
                .ToList();
            if (overloads.Count == 0)
            {
                return Report(TypeErrors.Unknown(source, call, target));
            }

            foreach (var overload in overloads)
            {
                if (Order(overload, call) is { } order && Match(overload, target, args, types, order) is { } result)
                {
                    return result;
                }
            }

            return Report(Operator(call, target, types) ?? TypeErrors.NoOverload(source, call, target, types, overloads));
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
                Operators.Index => TypeErrors.Index(source, call, types[0]!, types[1]!),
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
        private ExprType? Match(FunctionOverload overload, ExprType? target, IReadOnlyList<Expr> args, List<ExprType?> types, int[] order)
        {
            var bindings = new Dictionary<string, ExprType>(StringComparer.Ordinal);
            if (target is not null && !Types.Fits(target, overload.Receiver!, bindings))
            {
                return null;
            }

            for (var i = 0; i < args.Count; i++)
            {
                if (types[order[i]] is { } type && !Types.Fits(type, overload.Parameters[i], bindings))
                {
                    return null;
                }
            }

            for (var i = 0; i < args.Count; i++)
            {
                if (args[order[i]] is LambdaExpr lambda && !Lambda(lambda, Types.Substitute(overload.Parameters[i], bindings, keepUnbound: true), bindings))
                {
                    return null;
                }
            }

            return Types.Substitute(overload.Result, bindings);
        }

        /// <summary>Whether a lambda fits a function parameter; checked silently, then again aloud once it fits.</summary>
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
            _silent++;
            var before = Diagnostics.Count;
            var body = Type(lambda.Body);
            var clean = Diagnostics.Count == before;
            Diagnostics.RemoveRange(before, Diagnostics.Count - before);
            _silent--;
            var fits = clean && Types.Fits(body, function.Arguments[function.Arguments.Count - 1], bindings);
            if (fits && _silent == 0)
            {
                Type(lambda.Body);
            }

            _scopes.RemoveAt(_scopes.Count - 1);
            return fits;
        }

        private ExprType Branches(CallExpr call, ExprType whenTrue, ExprType whenFalse)
        {
            if (whenTrue.Kind == TypeKind.Error || whenFalse.Kind == TypeKind.Error)
            {
                return ExprType.Error;
            }

            return Types.Compatible(whenTrue, whenFalse)
                ? Types.Unify(whenTrue, whenFalse)
                : Report(TypeErrors.Branches(source, call, whenTrue, whenFalse));
        }

        private ExprType Equality(CallExpr call, ExprType left, ExprType right)
        {
            if (left.Kind == TypeKind.Error || right.Kind == TypeKind.Error)
            {
                return ExprType.Error;
            }

            if (Types.Compatible(left, right) || left.Kind == TypeKind.Null || right.Kind == TypeKind.Null)
            {
                return ExprType.Bool;
            }

            return Report(TypeErrors.Equality(source, call, left, right));
        }

        private ExprType Report(Diagnostic diagnostic)
        {
            Diagnostics.Add(diagnostic);
            return ExprType.Error;
        }
    }
}
