using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Evaluation;

/// <summary>Evaluates an expression with the supplied bindings. Runtime failures return an <see cref="ErrorValue"/>.</summary>
/// <example>
/// <code>
/// Evaluator.Evaluate(Parser.Parse("[1, 2, 3].map(x, x * 2)").Expression!, bindings)  ──▶ [2, 4, 6]
/// Evaluator.Evaluate(Parser.Parse("size(items) > 2").Expression!, { items: [1, 2, 3] }) ──▶ true
/// Evaluator.Evaluate(Parser.Parse("1 / 0").Expression!, bindings)                  ──▶ error(PM0302 1 / 0 divides by zero)
/// Evaluator.Evaluate(Parser.Parse("xs.all(x, xs.all(y, true))").Expression!, { xs: 10,000 items }, 1000)
///     ──▶ error(PM0318 the evaluation took more than 1000 steps; it does too much work to finish)
/// </code>
/// </example>
public static class Evaluator
{
    /// <summary>The default evaluation budget of one million steps.</summary>
    public const long DefaultStepLimit = 1_000_000;

    /// <summary>The value of an expression given values for its free names, within <see cref="DefaultStepLimit"/> steps.</summary>
    /// <param name="expression">The tree, from <see cref="Parser"/> or built in code.</param>
    /// <param name="bindings">The values of its free names. A name with no binding gives PM0312.</param>
    /// <returns>The result or an <see cref="ErrorValue"/> describing the failure.</returns>
    public static Value Evaluate(Expr expression, IReadOnlyDictionary<string, Value> bindings) => Evaluate(expression, bindings, DefaultStepLimit);

    /// <summary>The value of an expression given values for its free names, within <paramref name="stepLimit"/> steps.</summary>
    /// <param name="expression">The tree, from <see cref="Parser"/> or built in code.</param>
    /// <param name="bindings">The values of its free names. A name with no binding gives PM0312.</param>
    /// <param name="stepLimit">The work budget for the entire evaluation. Exceeding it stops the run with PM0318.</param>
    /// <returns>The result or an <see cref="ErrorValue"/> describing the failure.</returns>
    /// <remarks>
    /// Steps count evaluated nodes, loop iterations, collection entries examined for membership or equality,
    /// and the length of concatenated results. Limit input sizes separately to bound memory use.
    /// </remarks>
    public static Value Evaluate(Expr expression, IReadOnlyDictionary<string, Value> bindings, long stepLimit)
        => Evaluate(expression, bindings, stepLimit, string.Empty);

    /// <summary>
    /// The value of an expression whose names resolve in a container, as <see cref="Checker.Check(ParseResult, IShape, string)"/>
    /// resolves them, within <paramref name="stepLimit"/> steps.
    /// </summary>
    /// <param name="expression">The tree, from <see cref="Parser"/> or built in code.</param>
    /// <param name="bindings">The values of its free names, by their full names; a name with none gives PM0312.</param>
    /// <param name="stepLimit">The most steps the run may take; past it the whole run stops with PM0318.</param>
    /// <param name="container">The dotted namespace names resolve in; empty for none.</param>
    /// <returns>The value, or an error value saying what went wrong.</returns>
    public static Value Evaluate(Expr expression, IReadOnlyDictionary<string, Value> bindings, long stepLimit, string container)
    {
        if (expression.Depth > SyntaxErrors.DepthLimit)
        {
            return Errors.Deep(SyntaxErrors.DepthLimit);
        }

        try
        {
            return new Run(bindings ?? Empty, stepLimit, container ?? string.Empty).Value(expression);
        }
        catch (Spent)
        {
            // The whole run stops: an error caught by || or && part way would make the answer depend on the limit.
            return Errors.Steps(stepLimit);
        }
    }

    private static readonly IReadOnlyDictionary<string, Value> Empty = new Dictionary<string, Value>(StringComparer.Ordinal);

    private sealed class Spent : Exception;

    private sealed class Run(IReadOnlyDictionary<string, Value> bindings, long stepLimit, string container)
    {
        private readonly List<KeyValuePair<string, Value>> _scope = [];
        private Action<long>? _spend;
        private long _steps;

        private void Spend(long steps)
        {
            if (steps > stepLimit - _steps)
            {
                throw new Spent();
            }

            _steps += steps;
        }

        public Value Value(Expr expression)
        {
            Spend(1);
            return Node(expression);
        }

        private Value Node(Expr expression) => expression switch
        {
            ConstantExpr c => c.Value,
            IdentifierExpr i => Name(i.Name),
            SelectExpr { IsTest: true } s => ValueOperations.Has(Value(s.Operand), s.Field),
            SelectExpr s => Qualified(s) ?? ValueOperations.Select(Value(s.Operand), s.Field),
            ListExpr l when l.OptionalIndices.Count == 0 => Values.Value.List(l.Elements.Select(Value).ToList()),
            ListExpr l => List(l),
            MapExpr m => Map(m),
            ComprehensionExpr c => Loop(c),
            CallExpr c => Call(c),
            _ => Errors.NoFunction("=>"),
        };

        /// <summary>A list with optional elements, <c>[?x]</c>: each adds its value, or nothing when it has none.</summary>
        private Value List(ListExpr list)
        {
            var items = new List<Value>(list.Elements.Count);
            for (var i = 0; i < list.Elements.Count; i++)
            {
                var item = Value(list.Elements[i]);
                if (list.IsOptional(i) && ValueOperations.Unwrapped(item) is var unwrapped)
                {
                    if (unwrapped is null)
                    {
                        continue;
                    }

                    item = unwrapped;
                }

                items.Add(item);
            }

            return Values.Value.List(items);
        }

        /// <summary>A map, whose optional entries, <c>{?k: x}</c>, add their value, or nothing when it has none.</summary>
        private Value Map(MapExpr map)
        {
            var entries = new List<KeyValuePair<Value, Value>>(map.Entries.Count);
            foreach (var entry in map.Entries)
            {
                var key = Value(entry.Key);
                var value = Value(entry.Value);
                if (entry.IsOptional && ValueOperations.Unwrapped(value) is var unwrapped)
                {
                    if (unwrapped is null)
                    {
                        continue;
                    }

                    value = unwrapped;
                }

                entries.Add(new(key, value));
            }

            return Values.Value.Map(entries);
        }

        /// <summary>The value bound to the dotted name a selection spells (see <see cref="QualifiedNames"/>), or <c>null</c>.</summary>
        /// <remarks>Without a container or a dotted binding no selection can name a variable, so it costs nothing then.</remarks>
        private Value? Qualified(SelectExpr select)
            => QualifiedNames.Root(select) is { } root && Local(root) is null
                && (container.Length > 0 || Denotations.StartsDotted(root) || (_dotted ??= QualifiedNames.AnyDotted(bindings.Keys)))
                ? Named(QualifiedNames.Of(select, root))
                : null;

        private Value? Named(string name) => QualifiedNames.Resolve(name, container, Bound) ?? Denotations.Value(name);

        private bool? _dotted;

        private Value? Local(string name)
        {
            for (var i = _scope.Count - 1; i >= 0 && !QualifiedNames.Rooted(name); i--)
            {
                if (string.Equals(_scope[i].Key, name, StringComparison.Ordinal))
                {
                    return _scope[i].Value;
                }
            }

            return null;
        }

        private Value? Bound(string name) => bindings.TryGetValue(name, out var value) ? value : null;

        private Value Name(string name) => Local(name)
            ?? (container.Length == 0 && !QualifiedNames.Rooted(name) ? Bound(name) : QualifiedNames.Resolve(name, container, Bound))
            ?? Denotations.Value(name)
            ?? Errors.NoValue(name);

        private Value Loop(ComprehensionExpr loop)
        {
            var range = Value(loop.Range);
            var optional = Optionals.IsMacro(loop.Macro.Function);
            if ((optional ? Once(range) : ValueOperations.Items(range)) is not { } items)
            {
                return range as ErrorValue ?? Errors.Needs($"{loop.Macro.Function}()", optional ? "an optional" : "a list or a map", range);
            }

            var stopOnError = loop.IsMacroExpansion && loop.Macro.Function is "exists_one" or "filter" or "map";
            var accumulator = Value(loop.Initial);
            if (loop.Variable2.Length == 0)
            {
                foreach (var item in items)
                {
                    if (!Turn(loop, stopOnError, ref accumulator, item, null, out var badCondition))
                    {
                        if (badCondition is not null)
                        {
                            return badCondition;
                        }

                        break;
                    }
                }
            }
            else
            {
                // Over a list, the index and the item; over a map, the key and its value.
                var pairs = range is MapValue map ? map.Entries : items.Select(static (item, i) => new KeyValuePair<Value, Value>(Values.Value.Of((long)i), item));
                foreach (var pair in pairs)
                {
                    if (!Turn(loop, stopOnError, ref accumulator, pair.Key, pair.Value, out var badCondition))
                    {
                        if (badCondition is not null)
                        {
                            return badCondition;
                        }

                        break;
                    }
                }
            }

            _scope.Add(new(loop.Accumulator, accumulator));
            var result = Value(loop.Result);
            _scope.RemoveAt(_scope.Count - 1);
            return result;
        }

        /// <summary>What <c>optMap</c> and <c>optFlatMap</c> loop over: an optional's value, if it has one.</summary>
        private static IEnumerable<Value>? Once(Value range) => range switch
        {
            OptionalValue { Inner: { } value } => [value],
            OptionalValue => [],
            _ => null,
        };

        /// <summary>One turn of a loop, with its variables bound; whether the loop goes on.</summary>
        private bool Turn(ComprehensionExpr loop, bool stopOnError, ref Value accumulator, Value first, Value? second, out Value? badCondition)
        {
            Spend(1);
            var bound = second is null ? 2 : 3;
            _scope.Add(new(loop.Variable, first));
            if (second is not null)
            {
                _scope.Add(new(loop.Variable2, second));
            }

            _scope.Add(new(loop.Accumulator, accumulator));
            var condition = Value(loop.Condition);
            if (condition is not BoolValue truth)
            {
                for (var i = 0; i < bound; i++)
                {
                    _scope.RemoveAt(_scope.Count - 1);
                }

                badCondition = condition as ErrorValue ?? Errors.Needs($"{loop.Macro.Function}()", "a bool condition", condition);
                return false;
            }

            var go = truth.Truth;
            accumulator = go ? Value(loop.Step) : accumulator;
            for (var i = 0; i < bound; i++)
            {
                _scope.RemoveAt(_scope.Count - 1);
            }

            badCondition = null;
            return go && !(stopOnError && accumulator is ErrorValue);
        }

        private Value Call(CallExpr call)
        {
            if (Optionals.Qualified(call) is { } qualified)
            {
                return Call(qualified);
            }

            var args = call.Arguments;
            var plain = call.Target is null && call.Names.Count == 0;
            switch (call.Function)
            {
                // An optional's fallback is only worked out when it is needed, as in cel-go.
                case "or" when call.Target is not null && call.Names.Count == 0 && args.Count == 1:
                    return ValueOperations.Or(Value(call.Target), () => Value(args[0]));
                case "orValue" when call.Target is not null && call.Names.Count == 0 && args.Count == 1:
                    return ValueOperations.OrValue(Value(call.Target), () => Value(args[0]));
                case Operators.And when plain && args.Count == 2:
                    var left = Value(args[0]);
                    return left is BoolValue { Truth: false } ? left : ValueOperations.And(left, Value(args[1]));
                case Operators.Or when plain && args.Count == 2:
                    var first = Value(args[0]);
                    return first is BoolValue { Truth: true } ? first : ValueOperations.Or(first, Value(args[1]));
                case Operators.Conditional when plain && args.Count == 3:
                    return ValueOperations.Conditional(Value(args[0]), () => Value(args[1]), () => Value(args[2]));
            }

            if (call.Names.Count > 0 || args.Any(static a => a is LambdaExpr))
            {
                return Errors.NoFunction(call.Function);
            }

            if (call.Function == Parser.MapInsert && plain && args.Count == 3)
            {
                // transformMap's step: the running map, copied with one more entry, so it is charged like a join.
                var built = ValueOperations.Insert(Value(args[0]), Value(args[1]), Value(args[2]));
                Spend(built is MapValue m ? m.Count : 0);
                return built;
            }

            var target = call.Target is null ? null : Value(call.Target);
            var values = args.Select(Value).ToList();
            return Functions.Apply(call.Function, target, values, _spend ??= Spend);
        }
    }
}
