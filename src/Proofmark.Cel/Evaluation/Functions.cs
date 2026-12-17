using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Evaluation;

/// <summary>The built-in functions and operators by name, over evaluated values.</summary>
internal static class Functions
{
    public static Value Apply(string function, Value? target, IReadOnlyList<Value> args) => (function, target, args.Count) switch
    {
        (Operators.Add, null, 2) => ValueOperations.Add(args[0], args[1]),
        (Operators.Subtract, null, 2) => ValueOperations.Subtract(args[0], args[1]),
        (Operators.Multiply, null, 2) => ValueOperations.Multiply(args[0], args[1]),
        (Operators.Divide, null, 2) => ValueOperations.Divide(args[0], args[1]),
        (Operators.Remainder, null, 2) => ValueOperations.Remainder(args[0], args[1]),
        (Operators.Negate, null, 1) => ValueOperations.Negate(args[0]),
        (Operators.Not, null, 1) => ValueOperations.Not(args[0]),
        (Operators.NotStrictlyFalse, null, 1) => ValueOperations.NotStrictlyFalse(args[0]),
        (Operators.Equal, null, 2) => ValueOperations.Equal(args[0], args[1]),
        (Operators.NotEqual, null, 2) => ValueOperations.NotEqual(args[0], args[1]),
        (Operators.Less, null, 2) => ValueOperations.Less(args[0], args[1]),
        (Operators.LessOrEqual, null, 2) => ValueOperations.LessOrEqual(args[0], args[1]),
        (Operators.Greater, null, 2) => ValueOperations.Greater(args[0], args[1]),
        (Operators.GreaterOrEqual, null, 2) => ValueOperations.GreaterOrEqual(args[0], args[1]),
        (Operators.Index, null, 2) => ValueOperations.Index(args[0], args[1]),
        (Operators.In, null, 2) => ValueOperations.In(args[0], args[1]),
        ("size", null, 1) => ValueOperations.Size(args[0]),
        ("size", { } t, 0) => ValueOperations.Size(t),
        ("contains", { } t, 1) => ValueOperations.Contains(t, args[0]),
        ("startsWith", { } t, 1) => ValueOperations.StartsWith(t, args[0]),
        ("endsWith", { } t, 1) => ValueOperations.EndsWith(t, args[0]),
        ("matches", { } t, 1) => ValueOperations.Matches(t, args[0]),
        ("matches", null, 2) => ValueOperations.Matches(args[0], args[1]),
        ("int", null, 1) => ValueOperations.ToInt(args[0]),
        ("uint", null, 1) => ValueOperations.ToUint(args[0]),
        ("double", null, 1) => ValueOperations.ToDouble(args[0]),
        ("string", null, 1) => ValueOperations.ToText(args[0]),
        ("bytes", null, 1) => ValueOperations.ToBytes(args[0]),
        ("bool", null, 1) => ValueOperations.ToBool(args[0]),
        ("dyn", null, 1) => args[0],
        ("type", null, 1) => ValueOperations.TypeOf(args[0]),
        ("timestamp", null, 1) => ValueOperations.ToTimestamp(args[0]),
        ("duration", null, 1) => ValueOperations.ToDuration(args[0]),
        (Operators.OptionalIndex, null, 2) => ValueOperations.OptionalIndex(args[0], args[1]),
        (Operators.OptionalSelect, null, 2) when args[1] is StringValue field => ValueOperations.OptionalSelect(args[0], field.Text),
        (Optionals.Of, null, 1) => Value.OptionalOf(args[0]),
        (Optionals.OfNonZeroValue, null, 1) => ValueOperations.OfNonZeroValue(args[0]),
        (Optionals.None, null, 0) => Value.OptionalNone,
        ("hasValue", { } t, 0) => ValueOperations.HasValue(t),
        ("value", { } t, 0) => ValueOperations.ValueOf(t),
        _ => Accessor(function, target, args),
    };

    // A timestamp's or a duration's part, getHours() or getHours('UTC'); otherwise there is no such function.
    private static Value Accessor(string function, Value? target, IReadOnlyList<Value> args)
        => target is not null && args.Count <= 1 && Array.IndexOf(Builtins.Accessors, function) >= 0
            ? ValueOperations.TimePart(function, target, args.Count == 0 ? null : args[0])
            : target as ErrorValue ?? args.OfType<ErrorValue>().FirstOrDefault() ?? (Value)Errors.NoFunction(function);
}
