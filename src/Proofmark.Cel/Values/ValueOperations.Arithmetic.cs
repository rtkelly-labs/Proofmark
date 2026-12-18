namespace Proofmark.Values;

/// <summary>
/// The runtime value operations, with CEL's meaning. Generated tests and the interpreter both call them, so an
/// expression means the same thing either way. Every operation takes evaluated values and returns a value; an
/// error is returned as an <see cref="ErrorValue"/>, never thrown, and an error operand is passed through.
/// </summary>
public static partial class ValueOperations
{
    /// <summary>
    /// Addition: ints and uints (an overflow is an error), doubles, concatenation of strings, bytes and lists, and a
    /// duration added to a timestamp or a duration (a result out of range is an error).
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>1 + 2 ──▶ 3</c>, <c>"a" + "b" ──▶ "ab"</c>, <c>[1] + [2] ──▶ [1, 2]</c>, <c>9223372036854775807 + 1 ──▶ error</c>.</returns>
    /// <example>
    /// <code>
    /// Of(1), Of(2) -- Add() --> Of(3)
    /// Of("a"), Of("b") -- Add() --> Of("ab")
    /// List(Of(1)), List(Of(2)) -- Add() --> List(Of(1), Of(2))
    /// Of(9223372036854775807), Of(1) -- Add() --> Error("PM0301", "9223372036854775807 + 1 is out of the int range")
    /// </code>
    /// </example>
    public static Value Add(Value left, Value right) => Failed(left, right) ?? (left, right) switch
    {
        (IntValue a, IntValue b) => Checked(a.Number, b.Number, "+", static (x, y) => checked(x + y)),
        (UintValue a, UintValue b) => Checked(a.Number, b.Number, "+", static (x, y) => checked(x + y)),
        (DoubleValue a, DoubleValue b) => Value.Of(a.Number + b.Number),
        (StringValue a, StringValue b) => Value.Of(a.Text + b.Text),
        (BytesValue a, BytesValue b) => Value.OfBytes(a.Bytes.Concat(b.Bytes)),
        (ListValue a, ListValue b) => new ListValue([.. a.Items, .. b.Items]),
        (TimestampValue a, DurationValue b) => Time.Timestamp(a.Total + b.Total),
        (DurationValue a, TimestampValue b) => Time.Timestamp(a.Total + b.Total),
        (DurationValue a, DurationValue b) => Time.Duration(a.Total + b.Total),
        _ => Errors.Binary("+", left, right),
    };

    /// <summary>
    /// Subtraction of ints, uints and doubles (an int or uint result out of range is an error), of a duration from a
    /// timestamp or a duration, and of one timestamp from another, which gives a duration.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>3 - 5 ──▶ -2</c>, <c>0u - 1u ──▶ error</c>.</returns>
    /// <example>
    /// <code>
    /// Of(3), Of(5) -- Subtract() --> Of(-2)
    /// </code>
    /// </example>
    public static Value Subtract(Value left, Value right) => Failed(left, right) ?? (left, right) switch
    {
        (IntValue a, IntValue b) => Checked(a.Number, b.Number, "-", static (x, y) => checked(x - y)),
        (UintValue a, UintValue b) => Checked(a.Number, b.Number, "-", static (x, y) => checked(x - y)),
        (DoubleValue a, DoubleValue b) => Value.Of(a.Number - b.Number),
        (TimestampValue a, DurationValue b) => Time.Timestamp(a.Total - b.Total),
        (TimestampValue a, TimestampValue b) => Time.Duration(a.Total - b.Total),
        (DurationValue a, DurationValue b) => Time.Duration(a.Total - b.Total),
        _ => Errors.Binary("-", left, right),
    };

    /// <summary>Multiplication of ints, uints and doubles; an int or uint result out of range is an error.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>6 * 7 ──▶ 42</c>, <c>5000000000 * 5000000000 ──▶ error</c>.</returns>
    public static Value Multiply(Value left, Value right) => Failed(left, right) ?? (left, right) switch
    {
        (IntValue a, IntValue b) => Checked(a.Number, b.Number, "*", static (x, y) => checked(x * y)),
        (UintValue a, UintValue b) => Checked(a.Number, b.Number, "*", static (x, y) => checked(x * y)),
        (DoubleValue a, DoubleValue b) => Value.Of(a.Number * b.Number),
        _ => Errors.Binary("*", left, right),
    };

    /// <summary>Division: ints and uints truncate toward zero, and dividing by zero is an error; doubles follow IEEE 754.</summary>
    /// <param name="left">The dividend.</param>
    /// <param name="right">The divisor.</param>
    /// <returns><c>7 / 2 ──▶ 3</c>, <c>-7 / 2 ──▶ -3</c>, <c>1 / 0 ──▶ error</c>, <c>1.0 / 0.0 ──▶ +infinity</c>.</returns>
    public static Value Divide(Value left, Value right) => Failed(left, right) ?? (left, right) switch
    {
        (IntValue, IntValue { Number: 0 }) or (UintValue, UintValue { Number: 0 }) => Errors.ZeroDivisor(left, "/"),
        (IntValue { Number: long.MinValue }, IntValue { Number: -1 }) => Errors.OutOfRange($"{left} / -1", "int"),
        (IntValue a, IntValue b) => Value.Of(a.Number / b.Number),
        (UintValue a, UintValue b) => Value.Of(a.Number / b.Number),
        (DoubleValue a, DoubleValue b) => Value.Of(a.Number / b.Number),
        _ => Errors.Binary("/", left, right),
    };

    /// <summary>Remainder of ints and uints, with the sign of the dividend; a zero divisor is an error. Doubles have no remainder.</summary>
    /// <param name="left">The dividend.</param>
    /// <param name="right">The divisor.</param>
    /// <returns><c>7 % 3 ──▶ 1</c>, <c>-7 % 3 ──▶ -1</c>, <c>1 % 0 ──▶ error</c>.</returns>
    public static Value Remainder(Value left, Value right) => Failed(left, right) ?? (left, right) switch
    {
        (IntValue, IntValue { Number: 0 }) or (UintValue, UintValue { Number: 0 }) => Errors.ZeroDivisor(left, "%"),
        (IntValue { Number: long.MinValue }, IntValue { Number: -1 }) => Errors.OutOfRange($"{left} % -1", "int"),
        (IntValue a, IntValue b) => Value.Of(a.Number % b.Number),
        (UintValue a, UintValue b) => Value.Of(a.Number % b.Number),
        _ => Errors.Binary("%", left, right),
    };

    /// <summary>Negation of an int (the most negative int has no negation) or a double.</summary>
    /// <param name="operand">The operand.</param>
    /// <returns><c>-(5) ──▶ -5</c>, <c>-(-9223372036854775808) ──▶ error</c>, <c>-(1u) ──▶ error</c>.</returns>
    public static Value Negate(Value operand) => operand switch
    {
        ErrorValue => operand,
        IntValue { Number: long.MinValue } => Errors.OutOfRange($"-({operand})", "int"),
        IntValue i => Value.Of(-i.Number),
        DoubleValue d => Value.Of(-d.Number),
        _ => Errors.Unary("-", operand),
    };

    /// <summary>The first error of two operands, if either is one.</summary>
    private static Value? Failed(Value left, Value right) => left as ErrorValue ?? right as ErrorValue;

    private static Value Checked(long left, long right, string op, Func<long, long, long> apply)
    {
        try
        {
            return Value.Of(apply(left, right));
        }
        catch (OverflowException)
        {
            return Errors.OutOfRange($"{Value.Of(left)} {op} {Value.Of(right)}", "int");
        }
    }

    private static Value Checked(ulong left, ulong right, string op, Func<ulong, ulong, ulong> apply)
    {
        try
        {
            return Value.Of(apply(left, right));
        }
        catch (OverflowException)
        {
            return Errors.OutOfRange($"{Value.Of(left)} {op} {Value.Of(right)}", "uint");
        }
    }
}
