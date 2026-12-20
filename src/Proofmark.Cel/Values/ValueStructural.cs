using System.Runtime.CompilerServices;

namespace Proofmark.Values;

/// <summary>Structural equality and hashes over values, memoized by reference so shared graphs do linear work.</summary>
internal static class ValueStructural
{
    public static bool Equal(Value left, Value? right) => right is not null && Equal(left, right, null);

    private static bool Equal(Value left, Value right, Dictionary<ValuePair, bool>? memo)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is ListValue list)
        {
            return right is ListValue other && EqualList(list, other, memo);
        }

        if (left is MapValue map)
        {
            return right is MapValue other && EqualMap(map, other, memo);
        }

        return left.Equals(right);
    }

    private static bool EqualList(ListValue left, ListValue right, Dictionary<ValuePair, bool>? memo)
    {
        if (left.Items.Count != right.Items.Count)
        {
            return false;
        }

        if (memo is null && !HasContainer(left.Items))
        {
            for (var i = 0; i < left.Items.Count; i++)
            {
                if (!Equal(left.Items[i], right.Items[i]))
                {
                    return false;
                }
            }

            return true;
        }

        memo ??= new Dictionary<ValuePair, bool>(ValuePairComparer.Instance);
        var pair = new ValuePair(left, right);
        if (memo.TryGetValue(pair, out var known))
        {
            return known;
        }

        var same = true;
        for (var i = 0; i < left.Items.Count; i++)
        {
            if (!Equal(left.Items[i], right.Items[i], memo))
            {
                same = false;
                break;
            }
        }

        memo[pair] = same;
        return same;
    }

    private static bool EqualMap(MapValue left, MapValue right, Dictionary<ValuePair, bool>? memo)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        if (memo is null && !HasContainer(left.Entries))
        {
            return EqualEntries(left, right, null);
        }

        memo ??= new Dictionary<ValuePair, bool>(ValuePairComparer.Instance);
        var pair = new ValuePair(left, right);
        if (memo.TryGetValue(pair, out var known))
        {
            return known;
        }

        var same = EqualEntries(left, right, memo);
        memo[pair] = same;
        return same;
    }

    private static bool EqualEntries(MapValue left, MapValue right, Dictionary<ValuePair, bool>? memo)
    {
        foreach (var entry in left.Entries)
        {
            if (!right.TryGet(entry.Key, out var value) || !Equal(entry.Value, value, memo) || !ContainsKey(right.Entries, entry.Key))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsKey(IReadOnlyList<KeyValuePair<Value, Value>> entries, Value key)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Key.Equals(key))
            {
                return true;
            }
        }

        return false;
    }

    public static int Hash(Value value) => Hash(value, null);

    private static int Hash(Value value, Dictionary<Value, int>? memo)
    {
        switch (value)
        {
            case ListValue list:
                if (memo is null && !HasContainer(list.Items))
                {
                    var ordered = 17;
                    for (var i = 0; i < list.Items.Count; i++)
                    {
                        ordered = unchecked((ordered * 31) + list.Items[i].GetHashCode());
                    }

                    return ordered;
                }

                memo ??= new Dictionary<Value, int>(ReferenceComparer.Instance);
                if (memo.TryGetValue(list, out var listHash))
                {
                    return listHash;
                }

                var total = 17;
                for (var i = 0; i < list.Items.Count; i++)
                {
                    total = unchecked((total * 31) + Hash(list.Items[i], memo));
                }

                memo[list] = total;
                return total;
            case MapValue map:
                if (memo is null && !HasContainer(map.Entries))
                {
                    var unordered = 0;
                    foreach (var entry in map.Entries)
                    {
                        unordered = unchecked(unordered + ((entry.Key.GetHashCode() * 397) ^ entry.Value.GetHashCode()));
                    }

                    return unordered;
                }

                memo ??= new Dictionary<Value, int>(ReferenceComparer.Instance);
                if (memo.TryGetValue(map, out var mapHash))
                {
                    return mapHash;
                }

                var sum = 0;
                foreach (var entry in map.Entries)
                {
                    sum = unchecked(sum + ((Hash(entry.Key, memo) * 397) ^ Hash(entry.Value, memo)));
                }

                memo[map] = sum;
                return sum;
            default:
                return value.GetHashCode();
        }
    }

    private static bool HasContainer(IReadOnlyList<Value> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is ListValue or MapValue)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasContainer(IReadOnlyList<KeyValuePair<Value, Value>> entries)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Value is ListValue or MapValue)
            {
                return true;
            }
        }

        return false;
    }

    private readonly struct ValuePair(Value left, Value right)
    {
        public Value Left { get; } = left;

        public Value Right { get; } = right;
    }

    private sealed class ValuePairComparer : IEqualityComparer<ValuePair>
    {
        public static readonly ValuePairComparer Instance = new();

        public bool Equals(ValuePair x, ValuePair y) => ReferenceEquals(x.Left, y.Left) & ReferenceEquals(x.Right, y.Right);

        public int GetHashCode(ValuePair obj)
            => unchecked((RuntimeHelpers.GetHashCode(obj.Left) * 397) ^ RuntimeHelpers.GetHashCode(obj.Right));
    }

    private sealed class ReferenceComparer : IEqualityComparer<Value>
    {
        public static readonly ReferenceComparer Instance = new();

        public bool Equals(Value? x, Value? y) => ReferenceEquals(x, y);

        public int GetHashCode(Value obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
