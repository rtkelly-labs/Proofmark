using System.Globalization;
using System.Text;

namespace Proofmark.Values;

public static partial class ValueOperations
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary><c>int()</c>: from an int, a uint or a double (truncated toward zero) in range, or a decimal string.</summary>
    /// <param name="operand">The value to convert.</param>
    /// <returns><c>int(2.9) ──▶ 2</c>, <c>int("-12") ──▶ -12</c>, <c>int(1e99) ──▶ error</c>, <c>int("x") ──▶ error</c>.</returns>
    public static Value ToInt(Value operand) => operand switch
    {
        ErrorValue or IntValue => operand,
        UintValue u => u.Number <= long.MaxValue ? Value.Of((long)u.Number) : Errors.ConversionOutOfRange("int", operand, "int"),
        DoubleValue d => d.Number > -9.223372036854775808e18 && d.Number < 9.223372036854775807e18
            ? Value.Of((long)d.Number)
            : Errors.ConversionOutOfRange("int", operand, "int"),
        StringValue s => long.TryParse(s.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
            ? Value.Of(n)
            : Errors.ConversionUnreadable("int", operand, "an int"),
        TimestampValue t => Value.Of(t.Seconds),
        _ => Errors.Needs("int()", "an int, a uint, a double, a string or a timestamp", operand),
    };

    /// <summary><c>uint()</c>: from a non-negative int, a uint, a double (truncated toward zero) in range, or a decimal string.</summary>
    /// <param name="operand">The value to convert.</param>
    /// <returns><c>uint(2) ──▶ 2u</c>, <c>uint(-1) ──▶ error</c>, <c>uint("7") ──▶ 7u</c>.</returns>
    public static Value ToUint(Value operand) => operand switch
    {
        ErrorValue or UintValue => operand,
        IntValue i => i.Number >= 0 ? Value.Of((ulong)i.Number) : Errors.ConversionOutOfRange("uint", operand, "uint"),
        DoubleValue d => d.Number > -1.0 && d.Number < 1.8446744073709551615e19
            ? Value.Of((ulong)d.Number)
            : Errors.ConversionOutOfRange("uint", operand, "uint"),
        StringValue s => ulong.TryParse(s.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? Value.Of(n)
            : Errors.ConversionUnreadable("uint", operand, "a uint"),
        _ => Errors.Needs("uint()", "an int, a uint, a double or a string", operand),
    };

    /// <summary><c>double()</c>: from an int, a uint (to the nearest double), a double, or a number string.</summary>
    /// <param name="operand">The value to convert.</param>
    /// <returns><c>double(2) ──▶ 2.0</c>, <c>double("1e3") ──▶ 1000.0</c>, <c>double("x") ──▶ error</c>.</returns>
    public static Value ToDouble(Value operand) => operand switch
    {
        ErrorValue or DoubleValue => operand,
        IntValue i => Value.Of((double)i.Number),
        UintValue u => Value.Of((double)u.Number),
        StringValue s => ParseDouble(s.Text) is { } d ? Value.Of(d) : Errors.ConversionUnreadable("double", operand, "a double"),
        _ => Errors.Needs("double()", "an int, a uint, a double or a string", operand),
    };

    /// <summary><c>string()</c>: numbers in decimal, bools as words, and bytes that are valid UTF-8.</summary>
    /// <param name="operand">The value to convert.</param>
    /// <returns><c>string(12u) ──▶ "12"</c>, <c>string(-4.5e-3) ──▶ "-0.0045"</c>, <c>string(b"\xff") ──▶ error</c>.</returns>
    public static Value ToText(Value operand) => operand switch
    {
        ErrorValue or StringValue => operand,
        IntValue i => Value.Of(i.Number.ToString(CultureInfo.InvariantCulture)),
        UintValue u => Value.Of(u.Number.ToString(CultureInfo.InvariantCulture)),
        DoubleValue d => Value.Of(Shortest(d.Number)),
        BoolValue b => Value.Of(b.Truth ? "true" : "false"),
        BytesValue b => Utf8(b.Bytes) is { } text ? Value.Of(text) : Errors.NotUtf8(),
        TimestampValue t => Value.Of(Time.Format(t)),
        DurationValue d => Value.Of(Time.Format(d)),
        _ => Errors.Needs("string()", "a number, a bool, a string, bytes, a timestamp or a duration", operand),
    };

    /// <summary><c>bytes()</c>: a string as UTF-8, or bytes unchanged.</summary>
    /// <param name="operand">The value to convert.</param>
    /// <returns><c>bytes("ÿ") ──▶ b"\xc3\xbf"</c>.</returns>
    public static Value ToBytes(Value operand) => operand switch
    {
        ErrorValue or BytesValue => operand,
        StringValue s => Value.OfBytes(Encoding.UTF8.GetBytes(s.Text)),
        _ => Errors.Needs("bytes()", "a string or bytes", operand),
    };

    /// <summary><c>bool()</c>: a bool, or one of the strings <c>1 t true TRUE True 0 f false FALSE False</c>.</summary>
    /// <param name="operand">The value to convert.</param>
    /// <returns><c>bool("t") ──▶ true</c>, <c>bool("yes") ──▶ error</c>.</returns>
    public static Value ToBool(Value operand) => operand switch
    {
        ErrorValue or BoolValue => operand,
        StringValue { Text: "1" or "t" or "true" or "TRUE" or "True" } => Value.True,
        StringValue { Text: "0" or "f" or "false" or "FALSE" or "False" } => Value.False,
        StringValue => Errors.ConversionUnreadable("bool", operand, "a bool"),
        _ => Errors.Needs("bool()", "a bool or a string", operand),
    };

    /// <summary><c>type()</c>: the type of a value, its type parameters erased.</summary>
    /// <param name="operand">The value.</param>
    /// <returns><c>type(1) ──▶ int</c>, <c>type([1]) ──▶ list</c>, <c>type(null) ──▶ null_type</c>, <c>type(int) ──▶ type</c>.</returns>
    public static Value TypeOf(Value operand) => operand switch
    {
        ErrorValue => operand,
        _ => Value.Type(TypeName(operand.Kind)),
    };

    /// <summary>The name of the type of a value of a kind; never asked for an error's.</summary>
    internal static string TypeName(ValueKind kind) => kind switch
    {
        ValueKind.Null => "null_type",
        ValueKind.Bool => "bool",
        ValueKind.Int => "int",
        ValueKind.Uint => "uint",
        ValueKind.Double => "double",
        ValueKind.String => "string",
        ValueKind.Bytes => "bytes",
        ValueKind.List => "list",
        ValueKind.Map => "map",
        ValueKind.Timestamp => "google.protobuf.Timestamp",
        ValueKind.Duration => "google.protobuf.Duration",
        ValueKind.Optional => "optional_type",
        _ => "type",
    };

    /// <summary><c>timestamp()</c>: from an RFC 3339 string, from seconds since the Unix epoch, or a timestamp unchanged.</summary>
    /// <param name="operand">The value to convert.</param>
    /// <returns><c>timestamp('2009-02-13T23:31:30Z') ──▶ timestamp("2009-02-13T23:31:30Z")</c>, <c>timestamp(0)</c> is 1970-01-01, <c>timestamp('x') ──▶ error</c>.</returns>
    public static Value ToTimestamp(Value operand) => operand switch
    {
        ErrorValue or TimestampValue => operand,
        IntValue i => Time.Timestamp(i.Number * Time.Billion),
        StringValue s => Time.ParseTimestamp(s.Text) is { } nanos ? Time.Timestamp(nanos) : Errors.ConversionUnreadable("timestamp", operand, "a timestamp"),
        _ => Errors.Needs("timestamp()", "a string, an int or a timestamp", operand),
    };

    /// <summary><c>duration()</c>: from a string of numbers and units (<c>1h30m</c>, <c>-1.5s</c>, <c>100ms</c>), or a duration unchanged.</summary>
    /// <param name="operand">The value to convert.</param>
    /// <returns><c>duration('90s') ──▶ duration("90s")</c>, <c>duration('1h') == duration('3600s') ──▶ true</c>, <c>duration('x') ──▶ error</c>.</returns>
    public static Value ToDuration(Value operand) => operand switch
    {
        ErrorValue or DurationValue => operand,
        StringValue s => Time.ParseDuration(s.Text) is { } nanos ? Time.Duration(nanos) : Errors.ConversionUnreadable("duration", operand, "a duration"),
        _ => Errors.Needs("duration()", "a string or a duration", operand),
    };

    private static string? Utf8(IReadOnlyList<byte> bytes)
    {
        try
        {
            return StrictUtf8.GetString([.. bytes]);
        }
        // Stryker disable once Block : with the catch block emptied the method still returns null
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static double? ParseDouble(string text)
    {
        var trimmed = text.StartsWith("+", StringComparison.Ordinal) || text.StartsWith("-", StringComparison.Ordinal) ? text.Substring(1) : text;
        var sign = text.StartsWith("-", StringComparison.Ordinal) ? -1.0 : 1.0;
        return trimmed.ToUpperInvariant() switch
        {
            // Stryker disable once String : .NET Core 3.0 and later parse "infinity" in any case; the arm is for netstandard2.0 hosts on .NET Framework
            "INF" or "INFINITY" => sign * double.PositiveInfinity,
            // Stryker disable once String : .NET Core 3.0 and later parse "nan" in any case; the arm is for netstandard2.0 hosts on .NET Framework
            "NAN" => double.NaN,
            _ => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null,
        };
    }

    /// <summary>
    /// The shortest decimal that reads back as the same double, written with an exponent below 1e-4 and from 1e6
    /// (as Go's <c>%g</c> writes it, which CEL implementations share).
    /// </summary>
    internal static string Shortest(double number)
    {
        if (double.IsNaN(number))
        {
            return "NaN";
        }

        if (double.IsInfinity(number))
        {
            // Stryker disable once Equality : the number is an infinity here, never 0
            return number > 0 ? "+Inf" : "-Inf";
        }

        // "E16" can carry a digit too many; "R" is the shortest that round-trips.
        // Stryker disable once String : .NET Core 3.0 and later format the shortest round trip by default; "R" is for .NET Framework hosts
        var round = number.ToString("R", CultureInfo.InvariantCulture);
        var negative = round.StartsWith("-", StringComparison.Ordinal);
        var unsigned = negative ? round.Substring(1) : round;
        var exponentAt = unsigned.IndexOf("E", StringComparison.Ordinal);
        // Stryker disable once Equality : "R" never starts with an exponent
        var mantissa = exponentAt < 0 ? unsigned : unsigned.Substring(0, exponentAt);
        // Stryker disable once Equality : "R" never starts with an exponent
        var exponent = exponentAt < 0 ? 0 : int.Parse(unsigned.Substring(exponentAt + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var dot = mantissa.IndexOf(".", StringComparison.Ordinal);
        // Stryker disable once Equality : "R" never starts with a point
        var all = dot < 0 ? mantissa : mantissa.Remove(dot, 1);
        var significant = all.TrimStart('0');

        // The value is 0.<digits> x 10^point.
        // Stryker disable once Equality : "R" never starts with a point
        var point = (dot < 0 ? all.Length : dot) + exponent - (all.Length - significant.Length);
        var digits = significant;
        digits = digits.TrimEnd('0');
        if (digits.Length == 0)
        {
            return negative ? "-0" : "0";
        }

        var sign = negative ? "-" : string.Empty;
        var magnitude = point - 1;
        if (magnitude < -4 || magnitude >= 6)
        {
            var fraction = digits.Length > 1 ? "." + digits.Substring(1) : string.Empty;
            // Stryker disable once Equality : the exponent form is used only below -4 or from 6, never at 0
            var power = magnitude < 0 ? "-" + Math.Abs(magnitude).ToString("00", CultureInfo.InvariantCulture) : "+" + magnitude.ToString("00", CultureInfo.InvariantCulture);
            return $"{sign}{digits[0]}{fraction}e{power}";
        }

        if (point <= 0)
        {
            return $"{sign}0.{new string('0', -point)}{digits}";
        }

        return digits.Length <= point
            ? sign + digits + new string('0', point - digits.Length)
            : $"{sign}{digits.Substring(0, point)}.{digits.Substring(point)}";
    }
}
