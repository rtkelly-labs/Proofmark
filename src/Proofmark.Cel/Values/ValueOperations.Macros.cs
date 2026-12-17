namespace Proofmark.Values;

public static partial class ValueOperations
{
    /// <summary>
    /// <c>range.all(x, p)</c> over a list's items or a map's keys: <c>false</c> if any item gives <c>false</c> (even
    /// when another gives an error), otherwise the first error, otherwise <c>true</c>.
    /// </summary>
    /// <param name="range">The list or map.</param>
    /// <param name="predicate">The condition, given each item.</param>
    /// <returns><c>[1, 2].all(x, x > 0) ──▶ true</c>, <c>[0, 1].all(x, 1 / x > 0) ──▶ false</c>.</returns>
    public static Value All(Value range, Func<Value, Value> predicate) => Quantify(range, predicate, absorbing: false, "all()");

    /// <summary>
    /// <c>range.exists(x, p)</c>: <c>true</c> if any item gives <c>true</c> (even when another gives an error),
    /// otherwise the first error, otherwise <c>false</c>.
    /// </summary>
    /// <param name="range">The list or map.</param>
    /// <param name="predicate">The condition, given each item.</param>
    /// <returns><c>[1, 2].exists(x, x > 1) ──▶ true</c>, <c>[0, 2].exists(x, 2 / x == 1) ──▶ true</c>.</returns>
    public static Value Exists(Value range, Func<Value, Value> predicate) => Quantify(range, predicate, absorbing: true, "exists()");

    /// <summary><c>range.exists_one(x, p)</c>: whether exactly one item gives <c>true</c>; any error is the result.</summary>
    /// <param name="range">The list or map.</param>
    /// <param name="predicate">The condition, given each item.</param>
    /// <returns><c>[1, 2].exists_one(x, x > 1) ──▶ true</c>, <c>[1, 2].exists_one(x, x > 0) ──▶ false</c>.</returns>
    public static Value ExistsOne(Value range, Func<Value, Value> predicate)
    {
        if (Items(range) is not { } items)
        {
            return Fail(range, "exists_one()");
        }

        var count = 0L;
        foreach (var item in items)
        {
            switch (predicate(item))
            {
                case BoolValue b:
                    count += b.Truth ? 1 : 0;
                    break;
                case var other:
                    return other as ErrorValue ?? Errors.Needs("exists_one()", "a bool condition", other);
            }
        }

        return Value.Of(count == 1);
    }

    /// <summary><c>range.map(x, t)</c>: the list of each item transformed; the first error is the result.</summary>
    /// <param name="range">The list or map.</param>
    /// <param name="transform">The transform, given each item.</param>
    /// <returns><c>[1, 2].map(x, x * 2) ──▶ [2, 4]</c>.</returns>
    public static Value Map(Value range, Func<Value, Value> transform) => Map(range, static _ => Value.True, transform);

    /// <summary><c>range.map(x, p, t)</c>: the list of each item that passes the filter, transformed.</summary>
    /// <param name="range">The list or map.</param>
    /// <param name="filter">The filter, given each item.</param>
    /// <param name="transform">The transform, given each item that passes.</param>
    /// <returns><c>[1, 2, 3].map(x, x > 1, x * 10) ──▶ [20, 30]</c>.</returns>
    public static Value Map(Value range, Func<Value, Value> filter, Func<Value, Value> transform)
    {
        if (Items(range) is not { } items)
        {
            return Fail(range, "map()");
        }

        var results = new List<Value>();
        foreach (var item in items)
        {
            switch (filter(item))
            {
                case BoolValue { Truth: false }:
                    break;
                case BoolValue:
                    var result = transform(item);
                    if (result is ErrorValue)
                    {
                        return result;
                    }

                    results.Add(result);
                    break;
                case var other:
                    return other as ErrorValue ?? Errors.Needs("map()", "a bool filter", other);
            }
        }

        return Value.Nested(new ListValue(results));
    }

    /// <summary><c>range.filter(x, p)</c>: the list of items for which the condition is <c>true</c>.</summary>
    /// <param name="range">The list or map.</param>
    /// <param name="predicate">The condition, given each item.</param>
    /// <returns><c>[1, 2, 3].filter(x, x != 2) ──▶ [1, 3]</c>.</returns>
    public static Value Filter(Value range, Func<Value, Value> predicate) => Map(range, predicate, static item => item);

    /// <summary>The items a macro ranges over: a list's items or a map's keys.</summary>
    internal static IEnumerable<Value>? Items(Value range) => range switch
    {
        ListValue l => l.Items,
        MapValue m => m.Entries.Select(static e => e.Key),
        _ => null,
    };

    /// <summary>
    /// <c>transformMap</c>'s step: the map with one more entry. The keys come from the map looped over, so they are
    /// already keys and never repeat; an error in the value is the result.
    /// </summary>
    internal static Value Insert(Value map, Value key, Value value)
        => Failed(map, value) ?? MapValue.Create([.. ((MapValue)map).Entries, new KeyValuePair<Value, Value>(key, value)]);

    private static Value Fail(Value range, string macro) => range as ErrorValue ?? Errors.Needs(macro, "a list or a map", range);

    private static Value Quantify(Value range, Func<Value, Value> predicate, bool absorbing, string macro)
    {
        if (Items(range) is not { } items)
        {
            return Fail(range, macro);
        }

        Value? failure = null;
        foreach (var item in items)
        {
            switch (predicate(item))
            {
                case BoolValue b when b.Truth == absorbing:
                    return b;
                case BoolValue:
                    break;
                case var other:
                    failure ??= other as ErrorValue ?? Errors.Needs(macro, "a bool condition", other);
                    break;
            }
        }

        return failure ?? Value.Of(!absorbing);
    }
}
