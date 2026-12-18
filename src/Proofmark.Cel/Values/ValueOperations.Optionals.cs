namespace Proofmark.Values;

public static partial class ValueOperations
{
    /// <summary><c>optional.ofNonZeroValue(x)</c>: none when <paramref name="value"/> is its type's zero value, otherwise <c>optional.of(x)</c>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>
    /// <c>optional.ofNonZeroValue(1) ──▶ optional.of(1)</c>, <c>optional.ofNonZeroValue('') ──▶ optional.none()</c>. The zero
    /// values are as in cel-go: <c>null</c>, <c>false</c>, <c>0</c>, <c>0u</c>, <c>0.0</c>, <c>''</c>, <c>b''</c>, <c>[]</c>,
    /// <c>{}</c>, the zero duration and the epoch; a type or an optional is never zero.
    /// </returns>
    public static Value OfNonZeroValue(Value value) => value switch
    {
        ErrorValue => value,
        _ when IsZero(value) => Value.OptionalNone,
        _ => Value.OptionalOf(value),
    };

    /// <summary><c>o.hasValue()</c>: whether an optional holds a value.</summary>
    /// <param name="optional">The optional.</param>
    /// <returns><c>optional.of(1).hasValue() ──▶ true</c>, <c>optional.none().hasValue() ──▶ false</c>.</returns>
    public static Value HasValue(Value optional) => optional switch
    {
        OptionalValue o => Value.Of(o.HasValue),
        _ => Fail(optional, "hasValue()", "an optional"),
    };

    /// <summary><c>o.value()</c>: the value an optional holds.</summary>
    /// <param name="optional">The optional.</param>
    /// <returns><c>optional.of(1).value() ──▶ 1</c>, <c>optional.none().value() ──▶ error</c>.</returns>
    public static Value ValueOf(Value optional) => optional switch
    {
        OptionalValue o => o.Inner ?? Errors.Empty(),
        _ => Fail(optional, "value()", "an optional"),
    };

    /// <summary>
    /// <c>o.or(p)</c>: the optional if it holds a value, otherwise the other one, which is only worked out then.
    /// </summary>
    /// <param name="optional">The optional.</param>
    /// <param name="other">The other optional, worked out only when <paramref name="optional"/> is none.</param>
    /// <returns><c>optional.none().or(optional.of(1)) ──▶ optional.of(1)</c>, <c>optional.of(1).or(1 / 0) ──▶ optional.of(1)</c>.</returns>
    public static Value Or(Value optional, Func<Value> other) => optional switch
    {
        OptionalValue { HasValue: true } => optional,
        OptionalValue => other() is var chosen && chosen is OptionalValue or ErrorValue ? chosen : Errors.Needs("or()", "an optional", chosen),
        _ => Fail(optional, "or()", "an optional"),
    };

    /// <summary><c>o.orValue(x)</c>: the value the optional holds, otherwise <c>x</c>, which is only worked out then.</summary>
    /// <param name="optional">The optional.</param>
    /// <param name="fallback">The value to give when <paramref name="optional"/> is none, worked out only then.</param>
    /// <returns><c>optional.none().orValue(2) ──▶ 2</c>, <c>optional.of(1).orValue(1 / 0) ──▶ 1</c>.</returns>
    public static Value OrValue(Value optional, Func<Value> fallback) => optional switch
    {
        OptionalValue o => o.Inner ?? fallback(),
        _ => Fail(optional, "orValue()", "an optional"),
    };

    /// <summary>
    /// The optional selection <c>a.?f</c>: <c>optional.of(a.f)</c> when the map has the key <c>"f"</c>, otherwise none.
    /// From an optional it chains: none gives none, and <c>optional.of(a).?f</c> is <c>a.?f</c>.
    /// </summary>
    /// <param name="operand">The map, or an optional of one.</param>
    /// <param name="field">The field name.</param>
    /// <returns><c>{"a": 1}.?a ──▶ optional.of(1)</c>, <c>{}.?a ──▶ optional.none()</c>, <c>(1).?a ──▶ error</c>.</returns>
    public static Value OptionalSelect(Value operand, string field) => Chained(operand, field, "?" + field);

    /// <summary>An optional selection, its fault naming the field as the author wrote it: <c>.?f</c>, or <c>.f</c> from an optional.</summary>
    internal static Value Chained(Value operand, string field, string written) => operand switch
    {
        ErrorValue => operand,
        MapValue m => m.TryGet(Value.Of(field), out var value) ? Value.OptionalOf(value) : Value.OptionalNone,
        OptionalValue o => o.Inner is null ? o : Chained(o.Inner, field, written),
        _ => Errors.Fieldless(operand, written),
    };

    /// <summary>
    /// The optional index <c>a[?k]</c>: <c>optional.of(a[k])</c> when the list has the position or the map the key,
    /// otherwise none. From an optional it chains: none gives none, and <c>optional.of(a)[?k]</c> is <c>a[?k]</c>.
    /// </summary>
    /// <param name="container">The list or map, or an optional of one.</param>
    /// <param name="index">The index or key.</param>
    /// <returns><c>[1][?0] ──▶ optional.of(1)</c>, <c>[1][?5] ──▶ optional.none()</c>, <c>{}[?'a'] ──▶ optional.none()</c>.</returns>
    public static Value OptionalIndex(Value container, Value index) => Failed(container, index) ?? container switch
    {
        ListValue l => Position(index) switch
        {
            null => Errors.NotWhole(index),
            var i when i < 0 || i >= l.Items.Count => Value.OptionalNone,
            var i => Value.OptionalOf(l.Items[(int)i.Value]),
        },
        MapValue m => m.TryGet(index, out var value) ? Value.OptionalOf(value) : Value.OptionalNone,
        OptionalValue o => o.Inner is null ? o : OptionalIndex(o.Inner, index),
        _ => Errors.Needs("'[?]'", "a list or a map", container),
    };

    /// <summary>What an optional element (<c>[?x]</c>) or entry value (<c>{?k: x}</c>) adds: its value, or nothing for none.</summary>
    /// <returns>The value; <c>null</c> for none; an error when <paramref name="optional"/> is one or isn't an optional.</returns>
    internal static Value? Unwrapped(Value optional) => optional switch
    {
        OptionalValue o => o.Inner,
        _ => Fail(optional, "'?'", "an optional"),
    };

    private static Value Fail(Value got, string what, string needs) => got as ErrorValue ?? Errors.Needs(what, needs, got);

    private static bool IsZero(Value value) => value switch
    {
        NullValue => true,
        BoolValue b => !b.Truth,
        IntValue i => i.Number == 0,
        UintValue u => u.Number == 0,
        DoubleValue d => d.Number == 0,
        StringValue s => s.Text.Length == 0,
        BytesValue b => b.Length == 0,
        ListValue l => l.Items.Count == 0,
        MapValue m => m.Count == 0,
        TimestampValue t => t.Total == 0,
        DurationValue d => d.Total == 0,
        _ => false,
    };
}
