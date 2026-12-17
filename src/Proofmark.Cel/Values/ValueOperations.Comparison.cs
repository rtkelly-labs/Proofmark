namespace Proofmark.Values;

public static partial class ValueOperations
{
    /// <summary>
    /// Equality. Numbers compare by value across int, uint and double; lists and maps compare item by item; values of
    /// different kinds are unequal, not an error. <c>NaN</c> equals nothing.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>1 == 1.0 ──▶ true</c>, <c>[1, "a"] == [1u, "a"] ──▶ true</c>, <c>1 == "1" ──▶ false</c>.</returns>
    public static Value Equal(Value left, Value right) => Failed(left, right) ?? Value.Of(Same(left, right));

    /// <summary>Inequality: the negation of <see cref="Equal"/>.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>1 != 2 ──▶ true</c>, <c>1 != 1u ──▶ false</c>.</returns>
    public static Value NotEqual(Value left, Value right) => Failed(left, right) ?? Value.Of(!Same(left, right));

    /// <summary>Less than, over numbers (across kinds), strings (by code point), bytes, bools, timestamps and durations.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>1 &lt; 1.5 ──▶ true</c>, <c>"a" &lt; "b" ──▶ true</c>, <c>[1] &lt; [2] ──▶ error</c>.</returns>
    public static Value Less(Value left, Value right) => Ordered(left, right, "<", static order => order < 0);

    /// <summary>Less than or equal, over the kinds <see cref="Less"/> orders.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>2u &lt;= 2 ──▶ true</c>.</returns>
    public static Value LessOrEqual(Value left, Value right) => Ordered(left, right, "<=", static order => order <= 0);

    /// <summary>Greater than, over the kinds <see cref="Less"/> orders.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>true &gt; false ──▶ true</c>.</returns>
    public static Value Greater(Value left, Value right) => Ordered(left, right, ">", static order => order > 0);

    /// <summary>Greater than or equal, over the kinds <see cref="Less"/> orders.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>b"b" &gt;= b"a" ──▶ true</c>.</returns>
    public static Value GreaterOrEqual(Value left, Value right) => Ordered(left, right, ">=", static order => order >= 0);

    /// <summary>Whether two values are equal by the language's <c>==</c>; callers have already turned errors away.</summary>
    internal static bool Same(Value left, Value right)
    {
        if (Numeric(left) && Numeric(right))
        {
            return NumberOrder(left, right) == 0;
        }

        return (left, right) switch
        {
            (ListValue a, ListValue b) => a.Items.Count == b.Items.Count && a.Items.Zip(b.Items, Same).All(static same => same),
            (MapValue a, MapValue b) => a.Count == b.Count && a.Entries.All(e => b.TryGet(e.Key, out var v) && Same(e.Value, v)),
            (OptionalValue a, OptionalValue b) => a.Inner is { } x ? b.Inner is { } y && Same(x, y) : b.Inner is null,
            _ => left.Equals(right),
        };
    }

    private static Value Ordered(Value left, Value right, string op, Func<int, bool> holds)
    {
        if (Failed(left, right) is { } failed)
        {
            return failed;
        }

        int? order = (left, right) switch
        {
            _ when Numeric(left) && Numeric(right) => NumberOrder(left, right),
            (StringValue a, StringValue b) => CodePointOrder(a.Text, b.Text),
            (BytesValue a, BytesValue b) => BytesOrder(a.Bytes, b.Bytes),
            (BoolValue a, BoolValue b) => a.Truth.CompareTo(b.Truth),
            (TimestampValue a, TimestampValue b) => a.Total.CompareTo(b.Total),
            (DurationValue a, DurationValue b) => a.Total.CompareTo(b.Total),
            _ => int.MinValue,
        };
        return order == int.MinValue ? Errors.Binary(op, left, right) : Value.Of(order is { } o && holds(o));
    }

    private static bool Numeric(Value value) => value is IntValue or UintValue or DoubleValue;

    /// <summary>The order of two numbers of any kinds, exactly; <c>null</c> when either is <c>NaN</c>.</summary>
    private static int? NumberOrder(Value left, Value right) => (left, right) switch
    {
        (IntValue a, IntValue b) => a.Number.CompareTo(b.Number),
        (UintValue a, UintValue b) => a.Number.CompareTo(b.Number),
        (DoubleValue a, DoubleValue b) => double.IsNaN(a.Number) || double.IsNaN(b.Number) ? null : a.Number.CompareTo(b.Number),
        (IntValue a, UintValue b) => a.Number < 0 ? -1 : ((ulong)a.Number).CompareTo(b.Number),
        (UintValue a, IntValue b) => b.Number < 0 ? 1 : a.Number.CompareTo((ulong)b.Number),
        (DoubleValue a, _) => -NumberOrder(right, a),
        (IntValue a, _) => IntDoubleOrder(a.Number, ((DoubleValue)right).Number),
        _ => UintDoubleOrder(((UintValue)left).Number, ((DoubleValue)right).Number),
    };

    /// <summary>
    /// The order of an int and a double as CEL defines it: outside the int range the double decides, inside it the
    /// int is converted to a double, losing precision as CEL does. <c>9223372036854775807 &lt; 9223372036854775808.0
    /// ──▶ false</c>, <c>9007199254740993 == 9007199254740992.0 ──▶ true</c>.
    /// </summary>
    private static int? IntDoubleOrder(long whole, double number) => double.IsNaN(number) ? null
        : number < -9223372036854775808.0 ? 1
        : number > 9223372036854775807.0 ? -1
        : ((double)whole).CompareTo(number);

    /// <summary>The order of a uint and a double as CEL defines it; see <see cref="IntDoubleOrder"/>.</summary>
    private static int? UintDoubleOrder(ulong whole, double number) => double.IsNaN(number) ? null
        : number < 0 ? 1
        : number > 18446744073709551615.0 ? -1
        : ((double)whole).CompareTo(number);

    /// <summary>Strings in code point order (ordinal UTF-16 order differs above the surrogates).</summary>
    internal static int CodePointOrder(string left, string right)
    {
        var length = Math.Min(left.Length, right.Length);
        for (var i = 0; i < length; i++)
        {
            if (left[i] != right[i])
            {
                return Weight(left[i]).CompareTo(Weight(right[i]));
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    /// <summary>Surrogates (which encode code points above U+FFFF) sort after every other UTF-16 unit.</summary>
    private static int Weight(char c) => char.IsSurrogate(c) ? c + 0x10000 : c;

    private static int BytesOrder(IReadOnlyList<byte> left, IReadOnlyList<byte> right)
    {
        var length = Math.Min(left.Count, right.Count);
        for (var i = 0; i < length; i++)
        {
            if (left[i] != right[i])
            {
                return left[i].CompareTo(right[i]);
            }
        }

        return left.Count.CompareTo(right.Count);
    }
}
