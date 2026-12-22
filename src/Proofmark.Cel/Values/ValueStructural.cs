using System.Runtime.CompilerServices;

namespace Proofmark.Values;

internal static class ValueStructural
{
    public static bool Equal(Value left, Value? right) => right is not null && Equal(left, right, structural: true, null);

    public static bool Equal(Value left, Value right, bool structural, Action<long>? spend)
    {
        Stack<ValuePair>? pending = null;
        HashSet<ValuePair>? seen = null;

        // Skip repeated pairs of containers, never individual nodes. Even a shared list can contain NaN.
        bool Match(Value a, Value b)
        {
            while (a is OptionalValue oa)
            {
                if (b is not OptionalValue ob)
                {
                    return false;
                }

                if (oa.Inner is null || ob.Inner is null)
                {
                    return oa.Inner is null && ob.Inner is null;
                }

                spend?.Invoke(1);
                a = oa.Inner;
                b = ob.Inner;
            }

            if (b is OptionalValue)
            {
                return false;
            }

            if (a is not (ListValue or MapValue))
            {
                return structural ? a.Equals(b) : ValueOperations.SameScalar(a, b);
            }

            if (a.Kind != b.Kind)
            {
                return false;
            }

            var pair = new ValuePair(a, b);
            if ((seen ??= new HashSet<ValuePair>(ValuePairComparer.Instance)).Add(pair))
            {
                (pending ??= new Stack<ValuePair>()).Push(pair);
            }

            return true;
        }

        if (!Match(left, right))
        {
            return false;
        }

        while (pending is { Count: > 0 })
        {
            var pair = pending.Pop();
            if (pair.Left is ListValue list)
            {
                var other = (ListValue)pair.Right;
                if (list.Items.Count != other.Items.Count)
                {
                    return false;
                }

                for (var i = 0; i < list.Items.Count; i++)
                {
                    spend?.Invoke(1);
                    if (!Match(list.Items[i], other.Items[i]))
                    {
                        return false;
                    }
                }
            }
            else
            {
                var map = (MapValue)pair.Left;
                var other = (MapValue)pair.Right;
                if (map.Count != other.Count)
                {
                    return false;
                }

                foreach (var entry in map.Entries)
                {
                    spend?.Invoke(1);
                    if (!other.TryGet(entry.Key, structural, out var value) || !Match(entry.Value, value))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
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
            case OptionalValue optional:
                return optional.Inner is null ? -1 : Hash(optional.Inner, memo);
            default:
                return value.GetHashCode();
        }
    }

    private static bool HasContainer(IReadOnlyList<Value> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is ListValue or MapValue or OptionalValue)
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
            if (entries[i].Value is ListValue or MapValue or OptionalValue)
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
