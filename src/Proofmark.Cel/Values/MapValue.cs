using System.Text;

namespace Proofmark.Values;

/// <summary>
/// A map with int, uint, bool or string keys, kept in the order its entries were given. Numeric keys compare by
/// number, so <c>{1: "a"}[1u]</c> finds <c>"a"</c>.
/// </summary>
public sealed class MapValue : Value
{
    private readonly Prefix<KeyValuePair<Value, Value>> _entries;

    /// <summary>Each key's index in the entries' buffer; a key at or past <see cref="Count"/> is a later map's.</summary>
    private readonly Dictionary<MapKey, int> _lookup;

    /// <summary>A map over <paramref name="entries"/>, whose weight and depth its builder counts as it adds each entry.</summary>
    private MapValue(Prefix<KeyValuePair<Value, Value>> entries, Dictionary<MapKey, int> lookup, long weight, int depth)
    {
        _entries = entries;
        _lookup = lookup;
        Weight = weight;
        Depth = depth;
    }

    /// <summary>A map's weight with one more entry.</summary>
    private static long With(long weight, Value key, Value value) => Sum(Sum(weight, key.Weight), value.Weight);

    internal override long Weight { get; }

    internal override int Depth { get; }

    /// <inheritdoc/>
    public override ValueKind Kind => ValueKind.Map;

    /// <summary>The entries, in the order they were given.</summary>
    public IReadOnlyList<KeyValuePair<Value, Value>> Entries => _entries;

    /// <summary>The number of entries.</summary>
    public int Count => _entries.Count;

    /// <summary>The value for a key, if the map has it. A double key finds the int or uint key it equals.</summary>
    /// <param name="key">The key to look up.</param>
    /// <param name="value">The value found, or <c>null</c>.</param>
    /// <returns>Whether the map has the key.</returns>
    public bool TryGet(Value key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Value? value)
        => TryGet(key, exact: false, out value);

    internal bool TryGet(Value key, bool exact, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Value? value)
    {
        if (MapKey.TryLookup(key, out var lookup) && _lookup.TryGetValue(lookup, out var at) && at < Count
            && (!exact || _entries[at].Key.Kind == key.Kind))
        {
            value = _entries[at].Value;
            return true;
        }

        value = null;
        return false;
    }

    /// <inheritdoc/>
    public override bool Equals(Value? other) => ValueStructural.Equal(this, other);

    /// <inheritdoc/>
    /// <remarks>Entry order doesn't count, as it doesn't for equality.</remarks>
    public override int GetHashCode() => ValueStructural.Hash(this);

    internal static Value Create(IEnumerable<KeyValuePair<Value, Value>> entries)
    {
        var capacity = entries is ICollection<KeyValuePair<Value, Value>> collection ? collection.Count
            : entries is IReadOnlyCollection<KeyValuePair<Value, Value>> readOnly ? readOnly.Count : 0;
        var list = new List<KeyValuePair<Value, Value>>(capacity);
        var lookup = new Dictionary<MapKey, int>(capacity);
        var weight = 1L;
        var depth = 1;
        foreach (var entry in entries)
        {
            if (Add(entry, lookup, list.Count, ref weight, ref depth, out var normalized) is { } error)
            {
                return error;
            }

            list.Add(normalized);
        }

        return Nested(new MapValue(new Prefix<KeyValuePair<Value, Value>>(list, null), lookup, weight, depth));
    }

    internal static Value CreateOwned(KeyValuePair<Value, Value>[] entries)
    {
        var lookup = new Dictionary<MapKey, int>(entries.Length);
        var weight = 1L;
        var depth = 1;
        for (var i = 0; i < entries.Length; i++)
        {
            if (Add(entries[i], lookup, i, ref weight, ref depth, out var normalized) is { } error)
            {
                return error;
            }

            entries[i] = normalized;
        }

        return Nested(new MapValue(new Prefix<KeyValuePair<Value, Value>>(entries, null), lookup, weight, depth));
    }

    private static Value? Add(
        KeyValuePair<Value, Value> entry,
        Dictionary<MapKey, int> lookup,
        int index,
        ref long weight,
        ref int depth,
        out KeyValuePair<Value, Value> normalized)
    {
        var key = entry.Key ?? Null;
        var value = entry.Value ?? Null;
        normalized = new KeyValuePair<Value, Value>(key, value);
        if (key is ErrorValue)
        {
            return key;
        }

        if (value is ErrorValue)
        {
            return value;
        }

        if (!MapKey.TryCreate(key, out var mapKey))
        {
            return Errors.MapKeyType(key);
        }

        if (lookup.ContainsKey(mapKey))
        {
            return Errors.RepeatedKey(key);
        }

        lookup.Add(mapKey, index);
        weight = With(weight, key, value);
        depth = Math.Max(depth, value.Depth + 1);
        return null;
    }

    /// <summary>
    /// This map with one more entry, as <c>transformMap</c> builds its result, for an evaluation run that passes the same
    /// <paramref name="owner"/> each time. When this map is the whole of a buffer that run owns, the entry is appended
    /// to the buffer and its index shared, so a loop of inserts copies each entry once; otherwise the entries are
    /// copied. A key that is an error, of the wrong type or already in the map gives the error <see cref="Create"/> does.
    /// </summary>
    internal Value Insert(Value key, Value value, object owner)
    {
        if (key is ErrorValue)
        {
            return key;
        }

        if (!MapKey.TryCreate(key, out var mapKey))
        {
            return Errors.MapKeyType(key);
        }

        if (_lookup.TryGetValue(mapKey, out var at) && at < Count)
        {
            return Errors.RepeatedKey(key);
        }

        if (_entries.IsWholeFor(owner))
        {
            _lookup[mapKey] = Count;
            _entries.Buffer.Add(new KeyValuePair<Value, Value>(key, value));
            return Nested(new MapValue(new Prefix<KeyValuePair<Value, Value>>(_entries.Buffer, owner), _lookup, With(Weight, key, value), Math.Max(Depth, value.Depth + 1)));
        }

        var entries = new List<KeyValuePair<Value, Value>>(Count + 1);
        var lookup = new Dictionary<MapKey, int>(Count + 1);
        for (var i = 0; i < Count; i++)
        {
            entries.Add(_entries[i]);
            _ = MapKey.TryCreate(_entries[i].Key, out var existing);
            lookup.Add(existing, i);
        }

        lookup.Add(mapKey, Count);
        entries.Add(new KeyValuePair<Value, Value>(key, value));
        return Nested(new MapValue(new Prefix<KeyValuePair<Value, Value>>(entries, owner), lookup, With(Weight, key, value), Math.Max(Depth, value.Depth + 1)));
    }

    internal override void Write(StringBuilder text)
    {
        _ = text.Append('{');
        for (var i = 0; i < _entries.Count; i++)
        {
            _ = text.Append(i == 0 ? string.Empty : ", ");
            _entries[i].Key.Write(text);
            _ = text.Append(": ");
            _entries[i].Value.Write(text);
        }

        _ = text.Append('}');
    }
}

// Normalise numeric keys so equal numbers share a lookup slot.
internal readonly record struct MapKey(ValueKind Kind, decimal Number, string? Text)
{
    public static bool TryCreate(Value key, out MapKey mapKey)
    {
        mapKey = key switch
        {
            IntValue i => new MapKey(ValueKind.Int, i.Number, null),
            UintValue u => new MapKey(ValueKind.Int, u.Number, null),
            BoolValue b => new MapKey(ValueKind.Bool, b.Truth ? 1 : 0, null),
            StringValue s => new MapKey(ValueKind.String, 0, s.Text),
            _ => default,
        };
        return mapKey.Kind != ValueKind.Null;
    }

    // An integral double can look up a key even though it cannot be stored as one.
    public static bool TryLookup(Value key, out MapKey mapKey)
    {
        if (key is DoubleValue d)
        {
            var whole = Math.Truncate(d.Number);
            // In [-2^63, 2^64) a whole double converts exactly through long or ulong; (decimal)double rounds.
            var integral = whole.Equals(d.Number) && whole >= -9223372036854775808.0 && whole < 18446744073709551616.0;
            // Stryker disable once Equality : 0 converts alike through long or ulong
            mapKey = integral ? new MapKey(ValueKind.Int, whole >= 0 ? (decimal)(ulong)whole : (long)whole, null) : default;
            return integral;
        }

        return TryCreate(key, out mapKey);
    }
}
