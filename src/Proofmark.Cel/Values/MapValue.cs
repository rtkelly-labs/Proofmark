using System.Text;

namespace Proofmark.Values;

/// <summary>
/// A map with int, uint, bool or string keys, kept in the order its entries were given. Numeric keys compare by
/// number, so <c>{1: "a"}[1u]</c> finds <c>"a"</c>.
/// </summary>
public sealed class MapValue : Value
{
    private readonly System.Collections.ObjectModel.ReadOnlyCollection<KeyValuePair<Value, Value>> _entries;
    private readonly Dictionary<MapKey, Value> _lookup;

    private MapValue(List<KeyValuePair<Value, Value>> entries, Dictionary<MapKey, Value> lookup)
    {
        _entries = entries.AsReadOnly();
        _lookup = lookup;
        var weight = 1L;
        var depth = 0;
        foreach (var entry in entries)
        {
            weight = Sum(Sum(weight, entry.Key.Weight), entry.Value.Weight);
            depth = Math.Max(depth, entry.Value.Depth);
        }

        Weight = weight;
        Depth = depth + 1;
    }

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
    {
        value = null;
        return MapKey.TryLookup(key, out var lookup) && _lookup.TryGetValue(lookup, out value);
    }

    /// <inheritdoc/>
    public override bool Equals(Value? other)
        => other is MapValue m && m.Count == Count
            && _entries.All(e => m.TryGet(e.Key, out var v) && v.Equals(e.Value) && m._entries.Any(o => o.Key.Equals(e.Key)));

    /// <inheritdoc/>
    /// <remarks>Entry order doesn't count, as it doesn't for equality.</remarks>
    public override int GetHashCode()
    {
        var total = 0;
        foreach (var entry in _entries)
        {
            total = unchecked(total + ((entry.Key.GetHashCode() * 397) ^ entry.Value.GetHashCode()));
        }

        return total;
    }

    internal static Value Create(IEnumerable<KeyValuePair<Value, Value>> entries)
    {
        var list = new List<KeyValuePair<Value, Value>>();
        var lookup = new Dictionary<MapKey, Value>();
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

            lookup.Add(mapKey, value);
            list.Add(new KeyValuePair<Value, Value>(key, value));
        }

        return Nested(new MapValue(list, lookup));
    }

    internal override void Write(StringBuilder text)
    {
        text.Append('{');
        for (var i = 0; i < _entries.Count; i++)
        {
            text.Append(i == 0 ? string.Empty : ", ");
            _entries[i].Key.Write(text);
            text.Append(": ");
            _entries[i].Value.Write(text);
        }

        text.Append('}');
    }
}

/// <summary>A map key, normalised so that numbers equal by value find each other.</summary>
internal readonly record struct MapKey(ValueKind Kind, decimal Number, string? Text)
{
    /// <summary>A key for storing: only int, uint, bool and string values are keys.</summary>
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

    /// <summary>A key for looking up: as for storing, and also a double that equals an integer.</summary>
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
