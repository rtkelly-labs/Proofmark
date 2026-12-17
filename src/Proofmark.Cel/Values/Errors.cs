using System.Globalization;

namespace Proofmark.Values;

/// <summary>The runtime errors (PM03xx), each a value with a stable code and one sentence in Proofmark's words.</summary>
internal static class Errors
{
    public const string Overflow = "PM0301";
    public const string DivideByZero = "PM0302";
    public const string NoSuchKey = "PM0303";
    public const string IndexRange = "PM0304";
    public const string NoOverload = "PM0305";
    public const string ConversionRange = "PM0306";
    public const string ConversionText = "PM0307";
    public const string RepeatedKeyCode = "PM0308";
    public const string KeyType = "PM0309";
    public const string BadPattern = "PM0310";
    public const string PatternTimeout = "PM0311";
    public const string Unbound = "PM0312";
    public const string UnknownFunction = "PM0313";
    public const string InvalidUtf8 = "PM0314";
    public const string BadIndex = "PM0315";
    public const string NoFields = "PM0316";
    public const string TooDeep = "PM0317";
    public const string StepLimit = "PM0318";
    public const string EmptyOptional = "PM0319";

    public static ErrorValue OutOfRange(string expression, string kind)
        => new(Overflow, $"{Quoting.Bounded(expression)} is out of the {kind} range");

    public static ErrorValue ZeroDivisor(Value left, string op)
        => new(DivideByZero, $"{Quoting.Bounded(left)} {op} 0 divides by zero");

    public static ErrorValue MissingKey(Value key)
        => new(NoSuchKey, $"the map has no key {Quoting.Bounded(key)}");

    public static ErrorValue OutOfBounds(Value index, int count)
        => new(IndexRange, $"index {Quoting.Bounded(index)} is out of range for a list of {Wording.Count(count, "item")}");

    public static ErrorValue Binary(string op, Value left, Value right)
        => new(NoOverload, Wording.Binary(op, Wording.Describe(left.Kind), Wording.Describe(right.Kind), Wording.Conversion(left.Kind), Wording.Conversion(right.Kind)));

    public static ErrorValue Unary(string op, Value operand)
        => new(NoOverload, $"'{op}' can't negate {Wording.Describe(operand.Kind)}");

    public static ErrorValue Needs(string what, string needs, Value got)
        => new(NoOverload, $"{what} needs {needs}, but got {Wording.Describe(got.Kind)}");

    public static ErrorValue ConversionOutOfRange(string function, Value value, string kind)
        => new(ConversionRange, $"{function}({Quoting.Bounded(value)}) is out of the {kind} range");

    public static ErrorValue ConversionUnreadable(string function, Value value, string kind)
        => new(ConversionText, $"{function}({Quoting.Bounded(value)}) can't be read as {kind}");

    public static ErrorValue RepeatedKey(Value key)
        => new(RepeatedKeyCode, $"the map repeats the key {Quoting.Bounded(key)}");

    public static ErrorValue MapKeyType(Value key)
        => new(KeyType, $"{Wording.Describe(key.Kind)} can't be a map key; keys are ints, uints, bools or strings");

    public static ErrorValue Pattern(string pattern)
        => new(BadPattern, $"matches() can't use {Quoting.Bounded(Value.Of(pattern))}: it isn't a valid regular expression");

    public static ErrorValue PatternTooSlow(string pattern)
        => new(PatternTimeout, $"matches() gave up on {Quoting.Bounded(Value.Of(pattern))}: it took longer than a second");

    public static ErrorValue Empty()
        => new(EmptyOptional, "optional.none() has no value; test it with hasValue(), or give a default with orValue()");

    public static ErrorValue NoValue(string name)
        => new(Unbound, $"'{Quoting.Bounded(name)}' has no value");

    public static ErrorValue NoFunction(string name)
        => new(UnknownFunction, $"there is no function '{Quoting.Bounded(name)}'");

    public static ErrorValue NotUtf8()
        => new(InvalidUtf8, "string() needs bytes that are valid UTF-8");

    public static ErrorValue NotWhole(Value index)
        => new(BadIndex, $"a list index must be a whole number, but it was {Quoting.Bounded(index)}");

    public static ErrorValue DeepValue(int limit)
        => new(TooDeep, $"the value nests more than {limit.ToString(CultureInfo.InvariantCulture)} levels deep");

    public static ErrorValue Deep(int limit)
        => new(TooDeep, $"the expression nests more than {limit.ToString(CultureInfo.InvariantCulture)} levels deep");

    public static ErrorValue Steps(long limit)
        => new(StepLimit, $"the evaluation took more than {limit.ToString(CultureInfo.InvariantCulture)} steps; it does too much work to finish");

    public static ErrorValue TimeRange(string kind)
        => new(Overflow, kind == "timestamp"
            ? "the timestamp is out of range; timestamps run from 0001-01-01T00:00:00Z to 9999-12-31T23:59:59.999999999Z"
            : "the duration is out of range; durations run to 315576000000.999999999s either way");

    public static ErrorValue Zone(string zone)
        => new(ConversionText, $"{Quoting.Bounded(Value.Of(zone))} isn't a time zone; write UTC, an offset such as +11:00, or a name such as Australia/Sydney");

    public static ErrorValue Fieldless(Value operand, string field)
        => new(NoFields, $"'.{Quoting.Bounded(field)}' needs a map, but got {Wording.Describe(operand.Kind)}");
}

/// <summary>How messages name kinds and operations, shared by runtime errors and check diagnostics.</summary>
internal static class Wording
{
    public static string Describe(ValueKind kind) => kind switch
    {
        ValueKind.Null => "null",
        ValueKind.Bool => "a bool",
        ValueKind.Int => "an int",
        ValueKind.Uint => "a uint",
        ValueKind.Double => "a double",
        ValueKind.String => "a string",
        ValueKind.Bytes => "bytes",
        ValueKind.List => "a list",
        ValueKind.Map => "a map",
        ValueKind.Type => "a type",
        ValueKind.Timestamp => "a timestamp",
        ValueKind.Duration => "a duration",
        ValueKind.Optional => "an optional",
        _ => "an error",
    };

    /// <summary>The conversion function that makes a value of a kind, if there is one.</summary>
    public static string? Conversion(ValueKind kind) => kind switch
    {
        ValueKind.Bool => "bool",
        ValueKind.Int => "int",
        ValueKind.Uint => "uint",
        ValueKind.Double => "double",
        ValueKind.String => "string",
        ValueKind.Bytes => "bytes",
        _ => null,
    };

    /// <summary><c>'+' can't add a string and an int; convert one with string() or int()</c>.</summary>
    public static string Binary(string op, string left, string right, string? leftConversion, string? rightConversion)
    {
        var verb = op switch
        {
            "+" => $"add {left} and {right}",
            "-" => $"subtract {right} from {left}",
            "*" => $"multiply {left} by {right}",
            "/" => $"divide {left} by {right}",
            "%" => $"take the remainder of {left} by {right}",
            "in" => $"look for {left} in {right}",
            _ => $"compare {left} with {right}",
        };
        var hint = leftConversion is not null && rightConversion is not null && !string.Equals(leftConversion, rightConversion, StringComparison.Ordinal)
            ? $"; convert one with {leftConversion}() or {rightConversion}()"
            : string.Empty;
        return $"'{op}' can't {verb}{hint}";
    }

    public static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
