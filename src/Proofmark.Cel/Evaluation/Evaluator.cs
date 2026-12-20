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
    {
        if (expression.Depth > SyntaxErrors.DepthLimit)
        {
            return Errors.Deep(SyntaxErrors.DepthLimit);
        }

        try
        {
            return new Run(bindings ?? Empty, stepLimit).Value(expression);
        }
        catch (Spent)
        {
            // The whole run stops: an error caught by || or && part way would make the answer depend on the limit.
            return Errors.Steps(stepLimit);
        }
    }

    private static readonly IReadOnlyDictionary<string, Value> Empty = new Dictionary<string, Value>(StringComparer.Ordinal);

    private sealed class Spent : Exception;

    private sealed class Run(IReadOnlyDictionary<string, Value> bindings, long stepLimit)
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
            SelectExpr s => ValueOperations.Select(Value(s.Operand), s.Field),
            ListExpr l => Values.Value.List(l.Elements.Select(Value).ToList()),
            MapExpr m => Values.Value.Map(m.Entries.Select(e => new KeyValuePair<Value, Value>(Value(e.Key), Value(e.Value))).ToList()),
            ComprehensionExpr c => Loop(c),
            CallExpr c => Call(c),
            _ => Errors.NoFunction("=>"),
        };

        private Value Name(string name)
        {
            for (var i = _scope.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_scope[i].Key, name, StringComparison.Ordinal))
                {
                    return _scope[i].Value;
                }
            }

            return bindings.TryGetValue(name, out var value) ? value : Errors.NoValue(name);
        }

        private Value Loop(ComprehensionExpr loop)
        {
            var range = Value(loop.Range);
            if (ValueOperations.Items(range) is not { } items)
            {
                return range as ErrorValue ?? Errors.Needs($"{loop.Macro.Function}()", "a list or a map", range);
            }

            var stopOnError = loop.IsMacroExpansion && loop.Macro.Function is "exists_one" or "filter" or "map";
            var accumulator = Value(loop.Initial);
            foreach (var item in items)
            {
                Spend(1);
                _scope.Add(new(loop.Variable, item));
                _scope.Add(new(loop.Accumulator, accumulator));
                var condition = Value(loop.Condition);
                if (condition is not BoolValue truth)
                {
                    _scope.RemoveAt(_scope.Count - 1);
                    _scope.RemoveAt(_scope.Count - 1);
                    return condition as ErrorValue ?? Errors.Needs($"{loop.Macro.Function}()", "a bool condition", condition);
                }

                var go = truth.Truth;
                accumulator = go ? Value(loop.Step) : accumulator;
                _scope.RemoveAt(_scope.Count - 1);
                _scope.RemoveAt(_scope.Count - 1);
                if (!go || (stopOnError && accumulator is ErrorValue))
                {
                    break;
                }
            }

            _scope.Add(new(loop.Accumulator, accumulator));
            var result = Value(loop.Result);
            _scope.RemoveAt(_scope.Count - 1);
            return result;
        }

        private Value Call(CallExpr call)
        {
            var args = call.Arguments;
            var plain = call.Target is null && call.Names.Count == 0;
            switch (call.Function)
            {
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

            var target = call.Target is null ? null : Value(call.Target);
            var values = args.Select(Value).ToList();
            return Functions.Apply(call.Function, target, values, _spend ??= Spend);
        }
    }
}
