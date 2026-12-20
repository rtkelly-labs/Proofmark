using System.Globalization;
using System.Text;

namespace Proofmark.Values;

/// <summary>The kinds of runtime value; the set is closed.</summary>
public enum ValueKind
{
    /// <summary><c>null</c>.</summary>
    Null,

    /// <summary><c>true</c> or <c>false</c>.</summary>
    Bool,

    /// <summary>A signed 64-bit integer, such as <c>-3</c>.</summary>
    Int,

    /// <summary>An unsigned 64-bit integer, such as <c>3u</c>.</summary>
    Uint,

    /// <summary>A 64-bit floating-point number, such as <c>2.5</c>.</summary>
    Double,

    /// <summary>A string of Unicode code points, such as <c>"tea"</c>.</summary>
    String,

    /// <summary>A sequence of bytes, such as <c>b"tea"</c>.</summary>
    Bytes,

    /// <summary>A list, such as <c>[1, 2]</c>.</summary>
    List,

    /// <summary>A map with int, uint, bool or string keys, such as <c>{"a": 1}</c>.</summary>
    Map,

    /// <summary>An error, carried as a value: errors never throw.</summary>
    Error,

    /// <summary>A type, as a value: <c>int</c>, <c>list</c>, or what <c>type(x)</c> gives.</summary>
    Type,

    /// <summary>A point in time, <c>google.protobuf.Timestamp</c>: <c>timestamp('2009-02-13T23:31:30Z')</c>.</summary>
    Timestamp,

    /// <summary>A span of time, <c>google.protobuf.Duration</c>: <c>duration('1h30m')</c>.</summary>
    Duration,

    /// <summary>An optional, from CEL's optional types: a value, <c>optional.of(1)</c>, or none, <c>optional.none()</c>.</summary>
    Optional,
}

/// <summary>A runtime value. <c>Equals</c> distinguishes numeric kinds. Use <see cref="ValueOperations.Equal"/> for language equality.</summary>
/// <example>
/// <code>
/// Value.Of(2).ToString()                         ──▶ "2"
/// Value.Of("tea").ToString()                     ──▶ "\"tea\""
/// Value.List(Value.Of(1), Value.Of(2u)).ToString() ──▶ "[1, 2u]"
/// </code>
/// </example>
public abstract class Value : IEquatable<Value>
{
    private protected Value()
    {
    }

    /// <summary><c>null</c>.</summary>
    public static Value Null { get; } = new NullValue();

    /// <summary><c>true</c>.</summary>
    public static BoolValue True { get; } = new(true);

    /// <summary><c>false</c>.</summary>
    public static BoolValue False { get; } = new(false);

    private const int MinCachedInt = -1;
    private const int MaxCachedInt = 255;
    private static readonly IntValue[] CachedInts = BuildIntCache();

    private static IntValue[] BuildIntCache()
    {
        var values = new IntValue[MaxCachedInt - MinCachedInt + 1];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = new IntValue(i + MinCachedInt);
        }

        return values;
    }

    /// <summary>What kind of value this is.</summary>
    public abstract ValueKind Kind { get; }

    /// <summary>An int.</summary>
    /// <param name="number">The number.</param>
    /// <returns><c>Value.Of(3L) ──▶ 3</c>.</returns>
    public static Value Of(long number) =>
        number >= MinCachedInt && number <= MaxCachedInt
            ? CachedInts[(int)number - MinCachedInt]
            : new IntValue(number);

    /// <summary>A uint.</summary>
    /// <param name="number">The number.</param>
    /// <returns><c>Value.Of(3UL) ──▶ 3u</c>.</returns>
    public static Value Of(ulong number) => new UintValue(number);

    /// <summary>A double.</summary>
    /// <param name="number">The number.</param>
    /// <returns><c>Value.Of(2.5) ──▶ 2.5</c>.</returns>
    public static Value Of(double number) => new DoubleValue(number);

    /// <summary>A bool.</summary>
    /// <param name="truth">The truth value.</param>
    /// <returns><c>Value.Of(true) ──▶ true</c>.</returns>
    public static Value Of(bool truth) => truth ? True : False;

    /// <summary>A string; <c>null</c> gives <see cref="Null"/>.</summary>
    /// <param name="text">The text.</param>
    /// <returns><c>Value.Of("tea") ──▶ "tea"</c>.</returns>
    public static Value Of(string? text) => text is null ? Null : new StringValue(text);

    /// <summary>Bytes, copied; <c>null</c> gives <see cref="Null"/>.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns><c>Value.OfBytes([0x61]) ──▶ b"a"</c>.</returns>
    public static Value OfBytes(IEnumerable<byte>? bytes) => bytes is null ? Null : new BytesValue(bytes);

    /// <summary>A list of the values given. A list holding an error is that error.</summary>
    /// <param name="items">The items.</param>
    /// <returns><c>Value.List(Value.Of(1)) ──▶ [1]</c>.</returns>
    public static Value List(params Value[] items) => List((IEnumerable<Value>)items);

    /// <summary>
    /// A list of the values given. A list holding an error is that error, and a list nested more than 250 levels deep
    /// is an error (PM0317), so nothing that walks a value can run out of stack.
    /// </summary>
    /// <param name="items">The items.</param>
    /// <returns><c>Value.List([Value.Of(1)]) ──▶ [1]</c>.</returns>
    public static Value List(IEnumerable<Value> items)
    {
        var source = items ?? [];
        var capacity = source is ICollection<Value> collection ? collection.Count
            : source is IReadOnlyCollection<Value> readOnly ? readOnly.Count : 0;
        var list = new List<Value>(capacity);
        foreach (var item in source)
        {
            if (item is ErrorValue)
            {
                return item;
            }

            list.Add(item ?? Null);
        }

        return Nested(new ListValue(list));
    }

    internal static Value ListOwned(Value[] items)
    {
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (item is ErrorValue)
            {
                return item;
            }

            items[i] = item ?? Null;
        }

        return Nested(new ListValue(items));
    }

    /// <summary>The value, or PM0317 when it nests deeper than the parser lets an expression nest.</summary>
    internal static Value Nested(Value value) => value.Depth > Expressions.SyntaxErrors.DepthLimit ? Errors.DeepValue(Expressions.SyntaxErrors.DepthLimit) : value;

    /// <summary>
    /// A map of the entries given. A key that is not an int, uint, bool or string, a repeated key, or an error in a
    /// key or a value gives an error.
    /// </summary>
    /// <param name="entries">The entries, in order.</param>
    /// <returns><c>Value.Map([new(Value.Of("a"), Value.Of(1))]) ──▶ {"a": 1}</c>.</returns>
    public static Value Map(IEnumerable<KeyValuePair<Value, Value>> entries) => MapValue.Create(entries ?? []);

    internal static Value MapOwned(KeyValuePair<Value, Value>[] entries) => MapValue.CreateOwned(entries);

    /// <summary>A type, as a value: what <c>type(x)</c> gives and what <c>int</c> or <c>list</c> denote.</summary>
    /// <param name="name">The type's name, such as <c>int</c>, <c>list</c> or <c>null_type</c>.</param>
    /// <returns><c>Value.Type("int") ──▶ int</c>.</returns>
    public static TypeValue Type(string name) => new(name ?? string.Empty);

    /// <summary>A timestamp, from seconds since 1970-01-01T00:00:00Z and the nanoseconds past them.</summary>
    /// <param name="seconds">Whole seconds since the Unix epoch.</param>
    /// <param name="nanos">Nanoseconds past them, which may be negative or more than a second.</param>
    /// <returns><c>Value.Timestamp(0, 0) ──▶ timestamp("1970-01-01T00:00:00Z")</c>; an error outside the years 1 to 9999.</returns>
    public static Value Timestamp(long seconds, int nanos) => Time.Timestamp((seconds * Time.Billion) + nanos);

    /// <summary>A duration, from seconds and nanoseconds.</summary>
    /// <param name="seconds">Whole seconds.</param>
    /// <param name="nanos">Nanoseconds more, which may be negative or more than a second.</param>
    /// <returns><c>Value.Duration(90, 0) ──▶ duration("90s")</c>; an error beyond ten thousand years either way.</returns>
    public static Value Duration(long seconds, int nanos) => Time.Duration((seconds * Time.Billion) + nanos);

    /// <summary>The optional with no value, <c>optional.none()</c>.</summary>
    public static OptionalValue OptionalNone { get; } = new(null);

    /// <summary>An optional holding a value, <c>optional.of(value)</c>; an error is the result instead.</summary>
    /// <param name="value">The value it holds, which may be <c>null</c> or another optional.</param>
    /// <returns><c>Value.OptionalOf(Value.Of(1L)) ──▶ optional.of(1)</c>.</returns>
    public static Value OptionalOf(Value value) => value as ErrorValue ?? Nested(new OptionalValue(value ?? Null));

    /// <summary>An error with a stable code and a message.</summary>
    /// <param name="code">The code, such as <c>PM0302</c>.</param>
    /// <param name="message">One sentence saying what went wrong.</param>
    /// <returns>The error.</returns>
    public static ErrorValue Error(string code, string message) => new(code, message);

    /// <summary>The value written as an expression would write it (an error is written as <c>error(…)</c>).</summary>
    /// <returns><c>[1, "a", 2.5, 3u]</c>, for example.</returns>
    public override string ToString()
    {
        var text = new StringBuilder();
        Write(text);
        return text.ToString();
    }

    /// <inheritdoc/>
    public abstract bool Equals(Value? other);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Value other && Equals(other);

    /// <inheritdoc/>
    public abstract override int GetHashCode();

    private protected static int Ordered<T>(IEnumerable<T> items, Func<T, int> hash)
    {
        var total = 17;
        foreach (var item in items)
        {
            total = unchecked((total * 31) + hash(item));
        }

        return total;
    }

    internal abstract void Write(StringBuilder text);

    /// <summary>
    /// How much the value holds: one for a scalar, plus a string's or bytes' length, plus what each item, key or held
    /// value holds; at most <see cref="long.MaxValue"/>. Items can be shared, so <c>[a, a]</c> holds <c>a</c> twice and a
    /// handful of steps can build a value whose weight doubles with each level; the evaluator charges by weight.
    /// </summary>
    internal virtual long Weight => 1;

    /// <summary>How deep the value nests: one for a scalar, one more than its deepest item, key or held value.</summary>
    internal virtual int Depth => 1;

    /// <summary>The sum of two weights, saturating at <see cref="long.MaxValue"/>.</summary>
    private protected static long Sum(long left, long right) => left > long.MaxValue - right ? long.MaxValue : left + right;
}

internal sealed class NullValue : Value
{
    public override ValueKind Kind => ValueKind.Null;

    public override bool Equals(Value? other) => other is NullValue;

    public override int GetHashCode() => 0;

    internal override void Write(StringBuilder text) => text.Append("null");
}

/// <summary><c>true</c> or <c>false</c>.</summary>
/// <param name="truth">The truth value.</param>
public sealed class BoolValue(bool truth) : Value
{
    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Bool;

    /// <summary>The truth value.</summary>
    public bool Truth { get; } = truth;

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is BoolValue b && b.Truth == Truth;

    /// <inheritdoc/>
    // Stryker disable once Conditional : GetHashCode only promises equal values equal hashes
    public override int GetHashCode() => Truth ? 1 : 2;

    internal override void Write(StringBuilder text) => text.Append(Truth ? "true" : "false");
}

/// <summary>A signed 64-bit integer.</summary>
/// <param name="number">The number.</param>
public sealed class IntValue(long number) : Value
{
    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Int;

    /// <summary>The number.</summary>
    public long Number { get; } = number;

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is IntValue i && i.Number == Number;

    /// <inheritdoc/>
    public override int GetHashCode() => Number.GetHashCode();

    internal override void Write(StringBuilder text) => text.Append(Number.ToString(CultureInfo.InvariantCulture));
}

/// <summary>An unsigned 64-bit integer.</summary>
/// <param name="number">The number.</param>
public sealed class UintValue(ulong number) : Value
{
    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Uint;

    /// <summary>The number.</summary>
    public ulong Number { get; } = number;

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is UintValue u && u.Number == Number;

    /// <inheritdoc/>
    public override int GetHashCode() => Number.GetHashCode();

    internal override void Write(StringBuilder text) => text.Append(Number.ToString(CultureInfo.InvariantCulture)).Append('u');
}

/// <summary>A 64-bit floating-point number.</summary>
/// <param name="number">The number.</param>
public sealed class DoubleValue(double number) : Value
{
    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Double;

    /// <summary>The number.</summary>
    public double Number { get; } = number;

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is DoubleValue d && d.Number.Equals(Number);

    /// <inheritdoc/>
    public override int GetHashCode() => Number.GetHashCode();

    internal override void Write(StringBuilder text) => text.Append(Format(Number));

    // Keep a decimal point or exponent so parsing preserves the double kind.
    internal static string Format(double number)
    {
        if (double.IsNaN(number))
        {
            return "NaN";
        }

        if (double.IsInfinity(number))
        {
            // Stryker disable once Equality : the number is an infinity here, never 0
            return number > 0 ? "+infinity" : "-infinity";
        }

        // Stryker disable once String : .NET Core 3.0 and later format the shortest round trip by default; "R" is for .NET Framework hosts
        var text = number.ToString("R", CultureInfo.InvariantCulture);
        // Stryker disable once Equality : "R" never starts with a point or an exponent
        return text.IndexOfAny(['.', 'E']) >= 0 ? text.Replace('E', 'e') : text + ".0";
    }
}

/// <summary>A string.</summary>
/// <param name="text">The text.</param>
public sealed class StringValue(string text) : Value
{
    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.String;

    /// <summary>The text.</summary>
    public string Text { get; } = text;

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is StringValue s && string.Equals(s.Text, Text, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Text);

    internal override long Weight => 1L + Text.Length;

    internal override void Write(StringBuilder text) => Quoting.String(text, Text);
}

/// <summary>A sequence of bytes.</summary>
public sealed class BytesValue : Value
{
    private readonly byte[] _bytes;

    internal BytesValue(IEnumerable<byte> bytes) => _bytes = [.. bytes];

    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Bytes;

    /// <summary>The bytes, as a read-only view.</summary>
    public IReadOnlyList<byte> Bytes => new System.Collections.ObjectModel.ReadOnlyCollection<byte>(_bytes);

    internal int Length => _bytes.Length;

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is BytesValue b && b._bytes.SequenceEqual(_bytes);

    /// <inheritdoc/>
    public override int GetHashCode() => Ordered(_bytes, static b => b);

    internal override long Weight => 1L + _bytes.Length;

    internal override void Write(StringBuilder text) => Quoting.Bytes(text, _bytes);
}

/// <summary>A list.</summary>
public sealed class ListValue : Value
{
    /// <summary>The buffer this list is the start of, when a run may append to it; else <c>null</c>.</summary>
    private readonly Prefix<Value>? _prefix;

    /// <summary>A list that owns <paramref name="items"/>: callers pass a list nothing else holds.</summary>
    internal ListValue(IList<Value> items)
    {
        Items = new System.Collections.ObjectModel.ReadOnlyCollection<Value>(items);
        var weight = 1L;
        var depth = 0;
        foreach (var item in items)
        {
            weight = Sum(weight, item.Weight);
            depth = Math.Max(depth, item.Depth);
        }

        Weight = weight;
        Depth = depth + 1;
    }

    internal override long Weight { get; }

    internal override int Depth { get; }

    private ListValue(Prefix<Value> prefix, long weight, int depth)
    {
        Items = _prefix = prefix;
        Weight = weight;
        Depth = depth;
    }

    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.List;

    /// <summary>The items, in order, as a read-only view.</summary>
    public IReadOnlyList<Value> Items { get; }

    /// <summary>
    /// This list followed by <paramref name="right"/>, as <c>+</c> joins them, built for an evaluation run that passes
    /// the same <paramref name="owner"/> each time. When this list is the whole of a buffer that run owns, the join
    /// appends to the buffer and shares it, so a loop that joins its running list once per item (<c>map</c>,
    /// <c>filter</c>) copies each item once rather than once per later item. A buffer's first items never change, so
    /// every list over it keeps its own items; a join onto a list that is not the whole of its buffer copies.
    /// </summary>
    internal ListValue Join(ListValue right, object owner)
    {
        if (_prefix is { } prefix && prefix.IsWholeFor(owner))
        {
            AppendAll(prefix.Buffer, right.Items);
            return new ListValue(new Prefix<Value>(prefix.Buffer, owner), Sum(Weight, right.Weight - 1), Math.Max(Depth, right.Depth));
        }

        var buffer = new List<Value>(Items.Count + right.Items.Count);
        AppendAll(buffer, Items);
        AppendAll(buffer, right.Items);
        return new ListValue(new Prefix<Value>(buffer, owner), Sum(Weight, right.Weight - 1), Math.Max(Depth, right.Depth));
    }

    internal ListValue Append(Value item, object owner)
    {
        if (_prefix is { } prefix && prefix.IsWholeFor(owner))
        {
            prefix.Buffer.Add(item);
            return new ListValue(new Prefix<Value>(prefix.Buffer, owner), Sum(Weight, item.Weight), Math.Max(Depth, item.Depth + 1));
        }

        var buffer = new List<Value>(Items.Count + 1);
        AppendAll(buffer, Items);
        buffer.Add(item);
        return new ListValue(new Prefix<Value>(buffer, owner), Sum(Weight, item.Weight), Math.Max(Depth, item.Depth + 1));
    }

    // By index up to the count read first: the buffer may be the one being appended to (xs + xs).
    private static void AppendAll(IList<Value> buffer, IReadOnlyList<Value> items)
    {
        for (int i = 0, count = items.Count; i < count; i++)
        {
            buffer.Add(items[i]);
        }
    }

    /// <inheritdoc/>
    public override bool Equals(Value? other) => ValueStructural.Equal(this, other);

    /// <inheritdoc/>
    public override int GetHashCode() => ValueStructural.Hash(this);

    internal override void Write(StringBuilder text)
    {
        _ = text.Append('[');
        for (var i = 0; i < Items.Count; i++)
        {
            _ = text.Append(i == 0 ? string.Empty : ", ");
            Items[i].Write(text);
        }

        _ = text.Append(']');
    }
}

/// <summary>An error, carried as a value.</summary>
/// <param name="code">The stable code, such as <c>PM0302</c>.</param>
/// <param name="message">One sentence saying what went wrong.</param>
public sealed class ErrorValue(string code, string message) : Value
{
    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Error;

    /// <summary>The stable code, such as <c>PM0302</c>.</summary>
    public string Code { get; } = code;

    /// <summary>One sentence saying what went wrong.</summary>
    public string Message { get; } = message;

    /// <inheritdoc/>
    public override bool Equals(Value? other)
        => other is ErrorValue e && string.Equals(e.Code, Code, StringComparison.Ordinal) && string.Equals(e.Message, Message, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Code);

    internal override void Write(StringBuilder text) => text.Append("error(").Append(Code).Append(' ').Append(Message).Append(')');
}

/// <summary>
/// A type, as a value. Type parameters are erased, as in CEL: <c>type([1]) == type(['a'])</c>, and both are <c>list</c>.
/// </summary>
public sealed class TypeValue : Value
{
    internal TypeValue(string name) => Name = name;

    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Type;

    /// <summary>The type's name, such as <c>int</c>, <c>list</c> or <c>null_type</c>.</summary>
    public string Name { get; }

    /// <inheritdoc/>
    public override bool Equals(Value? other) => other is TypeValue t && string.Equals(t.Name, Name, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Name);

    internal override void Write(StringBuilder text) => text.Append(Name);
}

/// <summary>An optional, from CEL's optional types: a value (<c>optional.of(1)</c>) or none (<c>optional.none()</c>).</summary>
public sealed class OptionalValue : Value
{
    internal OptionalValue(Value? inner)
    {
        Inner = inner;
        Weight = Sum(1, inner?.Weight ?? 0);
        Depth = 1 + (inner?.Depth ?? 0);
    }

    internal override long Weight { get; }

    internal override int Depth { get; }

    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Optional;

    /// <summary>The value it holds, or <c>null</c> for none.</summary>
    public Value? Inner { get; }

    /// <summary>Whether it holds a value.</summary>
    public bool HasValue => Inner is not null;

    /// <inheritdoc/>
    public override bool Equals(Value? other) => ValueStructural.Equal(this, other);

    /// <inheritdoc/>
    public override int GetHashCode() => ValueStructural.Hash(this);

    internal override void Write(StringBuilder text)
    {
        if (Inner is null)
        {
            _ = text.Append("optional.none()");
            return;
        }

        Inner.Write(text.Append("optional.of("));
        _ = text.Append(')');
    }
}
