using System.Diagnostics;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Evaluation;

/// <summary>
/// Runs a strict CEL tree over the value operations, with no side effects. The result is a value or an error value
/// (<c>Value | Error</c>): a fault such as <c>1 / 0</c> is an <see cref="ErrorValue"/>, not an exception. Evaluation is
/// bounded: a tree built in code that nests deeper than the parser allows (PM0317), or a run past its step limit
/// (PM0318), stops with an error. A step is a node evaluated or a loop turn, and <c>+</c> on lists, strings and bytes
/// costs one more per element it builds, so repeated joins count their copying (a run appends a loop's joins to one
/// buffer, but is charged as if it copied). An operation that walks a value
/// (<c>==</c>, <c>!=</c>, <c>in</c> on a list, <c>contains</c>, <c>startsWith</c>, <c>endsWith</c>, <c>matches</c>) costs a step for
/// each item and character it may visit, and a list or map the run builds may hold no more than the step limit, counting
/// what it shares: <c>[a, a]</c> holds <c>a</c> twice. So the work a run does, and the size of what it gives back, stay
/// within its limit even for untrusted text. All the run's patterns share one second (PM0311).
/// </summary>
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

        return Evaluate(expression, bindings, stepLimit, container, ValueOperations.PatternTimeout);
    }

    /// <summary>As the public overload, with the time all the run's patterns may take together; tests shorten it.</summary>
    internal static Value Evaluate(Expr expression, IReadOnlyDictionary<string, Value> bindings, long stepLimit, string container, TimeSpan patternTime)
    {
        try
        {
            return new Run(bindings ?? Empty, stepLimit, container ?? string.Empty, patternTime).Value(expression);
        }
        catch (Spent)
        {
            // The whole run stops: an error caught by || or && part way would make the answer depend on the limit.
            return Errors.Steps(stepLimit);
        }
        catch (Slow slow)
        {
            // Likewise for time: a run whose patterns took their second stops, whatever an operator would absorb.
            return slow.Error;
        }
    }

    private static readonly IReadOnlyDictionary<string, Value> Empty = new Dictionary<string, Value>(StringComparer.Ordinal);

    private sealed class Spent : Exception;

    /// <summary>Why a run stopped: its patterns took their time. Private, and always caught by <see cref="Evaluate(Expr, IReadOnlyDictionary{string, Value}, long, string, TimeSpan)"/>.</summary>
    private sealed class Slow(ErrorValue error) : Exception
    {
        public ErrorValue Error { get; } = error;
    }

    private sealed class Run(IReadOnlyDictionary<string, Value> bindings, long stepLimit, string container, TimeSpan patternTime)
    {
        private readonly List<KeyValuePair<string, Value>> _scope = [];
        /// <summary>Marks the list buffers this run may append to (<see cref="ListValue.Join"/>); no other run has it.</summary>
        private readonly object _owner = new();
        private long _steps;
        private TimeSpan _patternTime = patternTime;

        private void Spend(long steps)
        {
            // Compared before adding, so a weight near long.MaxValue can't overflow the count back under the limit.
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
            ListExpr l when l.OptionalIndices.Count == 0 => Built(Values.Value.ListOwned(ListValues(l))),
            ListExpr l => List(l),
            MapExpr m => Map(m),
            ComprehensionExpr c => Loop(c),
            CallExpr c => Call(c),
            _ => Errors.NoFunction("=>"),
        };

        private Value[] ListValues(ListExpr list)
        {
            var items = new Value[list.Elements.Count];
            for (var i = 0; i < items.Length; i++)
            {
                items[i] = Value(list.Elements[i]);
            }

            return items;
        }

        /// <summary>A list with optional elements, <c>[?x]</c>: each adds its value, or nothing when it has none.</summary>
        private Value List(ListExpr list)
        {
            var items = new Value[list.Elements.Count];
            var count = 0;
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

                items[count++] = item;
            }

            if (count != items.Length)
            {
                Array.Resize(ref items, count);
            }

            return Built(Values.Value.ListOwned(items));
        }

        /// <summary>A map, whose optional entries, <c>{?k: x}</c>, add their value, or nothing when it has none.</summary>
        private Value Map(MapExpr map)
        {
            var entries = new KeyValuePair<Value, Value>[map.Entries.Count];
            var count = 0;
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

                entries[count++] = new(key, value);
            }

            if (count != entries.Length)
            {
                Array.Resize(ref entries, count);
            }

            return Built(Values.Value.MapOwned(entries));
        }

        /// <summary>
        /// A value the run built, which may hold no more than the step limit: sharing lets a few steps build
        /// <c>[a, a]</c> of <c>[a, a]</c>…, whose weight doubles each time, and anything that walked it would run unbounded.
        /// </summary>
        private Value Built(Value value)
            => value.Weight > stepLimit ? throw new Spent() : value;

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
                    var optional = Value(call.Target);
                    if (optional is OptionalValue { HasValue: true })
                    {
                        return optional;
                    }

                    if (optional is OptionalValue)
                    {
                        var chosen = Value(args[0]);
                        return chosen is OptionalValue or ErrorValue ? chosen : Errors.Needs("or()", "an optional", chosen);
                    }

                    return optional as ErrorValue ?? Errors.Needs("or()", "an optional", optional);
                case "orValue" when call.Target is not null && call.Names.Count == 0 && args.Count == 1:
                    var maybe = Value(call.Target);
                    if (maybe is OptionalValue value)
                    {
                        return value.Inner ?? Value(args[0]);
                    }

                    return maybe as ErrorValue ?? Errors.Needs("orValue()", "an optional", maybe);
                case Operators.And when plain && args.Count == 2:
                    var left = Value(args[0]);
                    return left is BoolValue { Truth: false } ? left : ValueOperations.And(left, Value(args[1]));
                case Operators.Or when plain && args.Count == 2:
                    var first = Value(args[0]);
                    return first is BoolValue { Truth: true } ? first : ValueOperations.Or(first, Value(args[1]));
                case Operators.Conditional when plain && args.Count == 3:
                    var condition = Value(args[0]);
                    return condition switch
                    {
                        ErrorValue => condition,
                        BoolValue { Truth: true } => Value(args[1]),
                        BoolValue => Value(args[2]),
                        _ => Errors.Needs("'?'", "a bool condition", condition),
                    };
            }

            if (call.Names.Count > 0 || HasLambda(args))
            {
                return Errors.NoFunction(call.Function);
            }

            if (call.Function == Parser.MapInsert && plain && args.Count == 3)
            {
                // transformMap's step: the running map with one more entry, appended to a buffer this run owns but
                // charged for every entry as if copied, like a join.
                var built = ValueOperations.Insert(Value(args[0]), Value(args[1]), Value(args[2]), _owner);
                Spend(built is MapValue m ? m.Count : 0);
                return Built(built);
            }

            if (call.Function == Operators.Add && plain && args.Count == 2)
            {
                var leftValue = Value(args[0]);
                if (args[1] is ListExpr { Elements.Count: 1, OptionalIndices.Count: 0 } single && leftValue is ListValue head)
                {
                    Spend(1);
                    var item = Value(single.Elements[0]);
                    if (item is ErrorValue)
                    {
                        return item;
                    }

                    if (item.Depth >= SyntaxErrors.DepthLimit)
                    {
                        return Errors.DeepValue(SyntaxErrors.DepthLimit);
                    }

                    // Charge before appending so a rejected join never allocates its result; a loop of joins still pays
                    // as if it copied, keeping the logical step limit independent of the buffer reuse below.
                    Spend((long)head.Items.Count + 1);
                    return Built(head.Append(item, _owner));
                }

                var rightValue = Value(args[1]);
                // Charge before joining so a rejected join never allocates its result.
                Spend((leftValue, rightValue) switch
                {
                    (ListValue a, ListValue b) => (long)a.Items.Count + b.Items.Count,
                    (StringValue a, StringValue b) => (long)a.Text.Length + b.Text.Length,
                    (BytesValue a, BytesValue b) => (long)a.Length + b.Length,
                    _ => 0,
                });
                var sum = leftValue is ListValue leftList && rightValue is ListValue rightList
                    ? leftList.Join(rightList, _owner)
                    : Functions.Apply(Operators.Add, null, leftValue, rightValue);
                return Built(sum);
            }

            var target = call.Target is null ? null : Value(call.Target);
            Value result;
            if (args.Count == 2)
            {
                result = Apply(call.Function, target, Value(args[0]), Value(args[1]));
            }
            else if (args.Count == 1 && !NeedsSecond(call.Function))
            {
                result = Apply(call.Function, target, Value(args[0]));
            }
            else if (args.Count == 0 && !NeedsSecond(call.Function))
            {
                result = Apply(call.Function, target);
            }
            else
            {
                var values = new List<Value>(args.Count);
                for (var i = 0; i < args.Count; i++)
                {
                    values.Add(Value(args[i]));
                }

                result = Apply(call.Function, target, values);
            }

            return result;
        }

        private static bool HasLambda(IReadOnlyList<Expr> args)
        {
            for (var i = 0; i < args.Count; i++)
            {
                if (args[i] is LambdaExpr)
                {
                    return true;
                }
            }

            return false;
        }

        private static readonly string[] SecondOperators =
            [Operators.Equal, Operators.NotEqual, Operators.In, Operators.Index, Operators.OptionalIndex];

        private static bool NeedsSecond(string function) => Array.IndexOf(SecondOperators, function) >= 0;

        /// <summary>
        /// A function applied, charged for what it is given: a step for each item and character of its operands, since
        /// it may read them all. Those that read a fixed part cost nothing more: an index (which pays for its key), the
        /// size of a list or map, <c>dyn</c>, <c>type</c> and the optionals; <c>+</c> pays for what it builds;
        /// <c>==</c> reads no further than the smaller side, and <c>in</c> on a map hashes only the key.
        /// </summary>
        private static readonly HashSet<string> Fixed = new(StringComparer.Ordinal)
        {
            Operators.Add, "dyn", "type", Optionals.Of, Optionals.OfNonZeroValue, Operators.OptionalSelect, "hasValue", "value",
        };

        private Value Apply(string function, Value? target)
        {
            Charge(function, target);
            return Functions.Apply(function, target);
        }

        private Value Apply(string function, Value? target, Value first)
        {
            if (function == "matches" && target is { } text)
            {
                return Matches(text, first);
            }

            Charge(function, target, first);
            return Functions.Apply(function, target, first);
        }

        private Value Apply(string function, Value? target, Value first, Value second)
        {
            if (function == "matches" && target is null)
            {
                return Matches(first, second);
            }

            Charge(function, target, first, second);
            return Functions.Apply(function, target, first, second);
        }

        private Value Apply(string function, Value? target, List<Value> values)
        {
            Charge(function, target, values);
            return Functions.Apply(function, target, values);
        }

        /// <summary>What <see cref="Apply(string, Value?, List{Value})"/> charges a function other than <c>matches</c>; operators always have their operands.</summary>
        private void Charge(string function, Value? target)
        {
            if (function == "size" && target is not StringValue)
            {
                return;
            }

            if (Fixed.Contains(function))
            {
                return;
            }

            Spend((target?.Weight ?? 1) - 1);
        }

        private void Charge(string function, Value? target, Value first)
        {
            if (function == "size" && target is not StringValue && first is not StringValue)
            {
                return;
            }

            if (Fixed.Contains(function))
            {
                return;
            }

            Spend((target?.Weight ?? 1) - 1);
            Spend(first.Weight - 1);
        }

        private void Charge(string function, Value? target, Value first, Value second)
        {
            switch (function)
            {
                case Operators.Equal or Operators.NotEqual:
                    Spend(Math.Min(first.Weight, second.Weight) - 1);
                    return;
                case Operators.In:
                    Spend((second is ListValue ? second : first).Weight - 1);
                    return;
                case Operators.Index or Operators.OptionalIndex:
                    Spend(second.Weight - 1);
                    return;
                case "size" when target is not StringValue && first is not StringValue && second is not StringValue:
                    return;
            }

            if (Fixed.Contains(function))
            {
                return;
            }

            Spend((target?.Weight ?? 1) - 1);
            Spend(first.Weight - 1);
            Spend(second.Weight - 1);
        }

        private void Charge(string function, Value? target, List<Value> values)
        {
            // Kept under seven labels, so the compiler writes no hash table with branches no input can reach.
            switch (function)
            {
                case Operators.Equal or Operators.NotEqual when values.Count == 2:
                    Spend(Math.Min(values[0].Weight, values[1].Weight) - 1);
                    return;
                case Operators.In when values.Count == 2:
                    Spend((values[1] is ListValue ? values[1] : values[0]).Weight - 1);
                    return;
                case Operators.Index or Operators.OptionalIndex when values.Count == 2:
                    Spend(values[1].Weight - 1);
                    return;
                case "size" when !HasString(target, values):
                    return;
            }

            if (Fixed.Contains(function))
            {
                return;
            }

            Spend((target?.Weight ?? 1) - 1);
            foreach (var value in values)
            {
                Spend(value.Weight - 1);
            }
        }

        private static bool HasString(Value? target, List<Value> values)
        {
            if (target is StringValue)
            {
                return true;
            }

            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] is StringValue)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// <c>matches</c>, within the time the run's patterns have left: the call that uses the last of it, or times out,
        /// stops the run (PM0311), so a loop of slow patterns costs one second in all, not one each.
        /// </summary>
        private Value Matches(Value text, Value pattern)
        {
            if (text is not StringValue || pattern is not StringValue written)
            {
                // An error, or a value that isn't a string: no pattern runs.
                return ValueOperations.Matches(text, pattern);
            }

            Spend(text.Weight - 1);
            Spend(pattern.Weight - 1);
            var clock = Stopwatch.StartNew();
            var matched = ValueOperations.Matches(text, pattern, _patternTime);
            _patternTime = matched is ErrorValue { Code: Errors.PatternTimeout } ? TimeSpan.Zero : _patternTime - clock.Elapsed;
            return _patternTime <= TimeSpan.Zero ? throw new Slow(Errors.PatternTooSlow(written.Text)) : matched;
        }
    }
}
