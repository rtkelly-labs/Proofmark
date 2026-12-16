using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Evaluation;

/// <summary>
/// Runs a tree over the value operations. It is internal by design: every Proofmark text ends in a verdict, so no
/// public entry point returns a value. The conformance suite runs through it, and the closed interpreter will
/// build on it.
/// </summary>
internal static class Evaluator
{
    /// <summary>The value of an expression, given the values of its free names; errors are values.</summary>
    public static Value Evaluate(Expr expression, IReadOnlyDictionary<string, Value> bindings)
        => new Run(bindings).Value(expression);

    private sealed class Run(IReadOnlyDictionary<string, Value> bindings)
    {
        private readonly List<KeyValuePair<string, Value>> _scope = [];

        public Value Value(Expr expression) => expression switch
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

            var accumulator = Value(loop.Initial);
            foreach (var item in items)
            {
                _scope.Add(new(loop.Variable, item));
                _scope.Add(new(loop.Accumulator, accumulator));
                var go = Value(loop.Condition) is not BoolValue { Truth: false };
                accumulator = go ? Value(loop.Step) : accumulator;
                _scope.RemoveRange(_scope.Count - 2, 2);
                if (!go)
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
            return Functions.Apply(call.Function, target, values);
        }
    }
}
