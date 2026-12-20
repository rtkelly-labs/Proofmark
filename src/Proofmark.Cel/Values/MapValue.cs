using System.Text;

namespace Proofmark.Values;

/// <summary>
/// A map with int, uint, bool or string keys, kept in the order its entries were given. Numeric keys compare by
/// number, so <c>{1: "a"}[1u]</c> finds <c>"a"</c>.
/// </summary>
public sealed class MapValue : Value
{
    private readonly System.Collections.ObjectModel.ReadOnlyCollection<KeyValuePair<Value, Value>> _entries;
    private readonly Dictionary<MapKey, int> _lookup;

    private MapValue(List<KeyValuePair<Value, Value>> entries, Dictionary<MapKey, int> lookup)
    {
        _entries = entries.AsReadOnly();
        _lookup = lookup;
    }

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
        if (MapKey.TryLookup(key, out var lookup) && _lookup.TryGetValue(lookup, out var index)
            && (!exact || _entries[index].Key.Kind == key.Kind))
        {
            value = _entries[index].Value;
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
        var list = new List<KeyValuePair<Value, Value>>();
        var lookup = new Dictionary<MapKey, int>();
        foreach (var entry in entries)
        {
            var key = entry.Key ?? Null;
            var value = entry.Value ?? Null;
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

            lookup.Add(mapKey, list.Count);
            list.Add(new KeyValuePair<Value, Value>(key, value));
        }

        return new MapValue(list, lookup);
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
