using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Evaluation;

/// <summary>
/// The built-in functions and operators by name, over evaluated values. <c>matches</c> is the evaluator's own, which
/// holds a run's patterns to one time limit.
/// </summary>
internal static class Functions
{
    public static Value Apply(string function, Value? target) => (function, target) switch
    {
        (Optionals.None, null) => Value.OptionalNone,
        ("size", { } t) => ValueOperations.Size(t),
        ("hasValue", { } t) => ValueOperations.HasValue(t),
        ("value", { } t) => ValueOperations.ValueOf(t),
        _ => Accessor(function, target),
    };

    public static Value Apply(string function, Value? target, Value first) => (function, target) switch
    {
        (Operators.Negate, null) => ValueOperations.Negate(first),
        (Operators.Not, null) => ValueOperations.Not(first),
        (Operators.NotStrictlyFalse, null) => ValueOperations.NotStrictlyFalse(first),
        ("size", null) => ValueOperations.Size(first),
        ("contains", { } t) => ValueOperations.Contains(t, first),
        ("startsWith", { } t) => ValueOperations.StartsWith(t, first),
        ("endsWith", { } t) => ValueOperations.EndsWith(t, first),
        ("int", null) => ValueOperations.ToInt(first),
        ("uint", null) => ValueOperations.ToUint(first),
        ("double", null) => ValueOperations.ToDouble(first),
        ("string", null) => ValueOperations.ToText(first),
        ("bytes", null) => ValueOperations.ToBytes(first),
        ("bool", null) => ValueOperations.ToBool(first),
        ("dyn", null) => first,
        ("type", null) => ValueOperations.TypeOf(first),
        ("timestamp", null) => ValueOperations.ToTimestamp(first),
        ("duration", null) => ValueOperations.ToDuration(first),
        (Optionals.Of, null) => Value.OptionalOf(first),
        (Optionals.OfNonZeroValue, null) => ValueOperations.OfNonZeroValue(first),
        _ => Accessor(function, target, first),
    };

    public static Value Apply(string function, Value? target, Value first, Value second) => (function, target) switch
    {
        (Operators.Add, null) => ValueOperations.Add(first, second),
        (Operators.Subtract, null) => ValueOperations.Subtract(first, second),
        (Operators.Multiply, null) => ValueOperations.Multiply(first, second),
        (Operators.Divide, null) => ValueOperations.Divide(first, second),
        (Operators.Remainder, null) => ValueOperations.Remainder(first, second),
        (Operators.Equal, null) => ValueOperations.Equal(first, second),
        (Operators.NotEqual, null) => ValueOperations.NotEqual(first, second),
        (Operators.Less, null) => ValueOperations.Less(first, second),
        (Operators.LessOrEqual, null) => ValueOperations.LessOrEqual(first, second),
        (Operators.Greater, null) => ValueOperations.Greater(first, second),
        (Operators.GreaterOrEqual, null) => ValueOperations.GreaterOrEqual(first, second),
        (Operators.Index, null) => ValueOperations.Index(first, second),
        (Operators.In, null) => ValueOperations.In(first, second),
        (Operators.OptionalIndex, null) => ValueOperations.OptionalIndex(first, second),
        (Operators.OptionalSelect, null) when second is StringValue field => ValueOperations.OptionalSelect(first, field.Text),
        _ => Accessor(function, target, first, second),
    };

    public static Value Apply(string function, Value? target, IReadOnlyList<Value> args) => Accessor(function, target, args);

    private static Value Accessor(string function, Value? target)
    {
        if (target is not null && Array.IndexOf(Builtins.Accessors, function) >= 0)
        {
            return ValueOperations.TimePart(function, target, null);
        }

        return target as ErrorValue ?? (Value)Errors.NoFunction(function);
    }

    private static Value Accessor(string function, Value? target, Value first)
    {
        if (target is not null && Array.IndexOf(Builtins.Accessors, function) >= 0)
        {
            return ValueOperations.TimePart(function, target, first);
        }

        return target as ErrorValue ?? first as ErrorValue ?? (Value)Errors.NoFunction(function);
    }

    private static Value Accessor(string function, Value? target, Value first, Value second) =>
        target as ErrorValue ?? first as ErrorValue ?? second as ErrorValue ?? (Value)Errors.NoFunction(function);

    private static ErrorValue Accessor(string function, Value? target, IReadOnlyList<Value> args)
    {
        if (target is ErrorValue error)
        {
            return error;
        }

        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is ErrorValue argError)
            {
                return argError;
            }
        }

        return (ErrorValue)Errors.NoFunction(function);
    }
}
