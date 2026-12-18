namespace Linq;

/// <summary>
/// System.Linq's own behaviour, claimed through a thin wrapper: each method forwards to <see cref="Enumerable"/>, so
/// every claim here is a claim about LINQ. Where CEL has the same idea (map, filter, exists, all, size), the claim's
/// outcome is written in CEL too, so the two are checked against each other.
/// </summary>
public static class Seq
{
    /// <summary>LINQ's Select: each item mapped, in order. CEL's map agrees.</summary>
    /// <code>
    /// [1, 2, 3] -- Select(x => x * 2) --> [2, 4, 6]
    /// [1, 2, 3] -- Select(x => x * 2) --> [1, 2, 3].map(x, x * 2)
    /// ["a", "bc"] -- Select(s => size(s)) --> [1, 2]
    /// Empty -- Select(x => x * 2) --> []
    /// </code>
    public static IEnumerable<TOut> Select<T, TOut>(IEnumerable<T> items, Func<T, TOut> map) => items.Select(map);

    /// <summary>LINQ's Where: the items that pass, in order. CEL's filter agrees.</summary>
    /// <code>
    /// [1, 2, 3, 4] -- Where(x => x % 2 == 0) --> [2, 4]
    /// [1, 2, 3, 4] -- Where(x => x % 2 == 0) --> [1, 2, 3, 4].filter(x, x % 2 == 0)
    /// [1, 3] -- Where(x => x % 2 == 0) --> []
    /// </code>
    public static IEnumerable<T> Where<T>(IEnumerable<T> items, Func<T, bool> keep) => items.Where(keep);

    /// <summary>LINQ's First: the first item, or the first that passes; an empty sequence throws.</summary>
    /// <code>
    /// [3, 1, 2] -- First() --> 3
    /// Empty -- First() --> throws InvalidOperationException
    /// </code>
    /// <code lang="pending">
    /// [] -- First() --> throws InvalidOperationException
    /// </code>
    public static T First<T>(IEnumerable<T> items) => items.First();

    /// <summary>LINQ's FirstOrDefault: the first item, or the type's default (0 for an int) when there is none.</summary>
    /// <code>
    /// [3, 1, 2] -- FirstOrDefault() --> 3
    /// Empty -- FirstOrDefault() --> 0
    /// </code>
    public static T? FirstOrDefault<T>(IEnumerable<T> items) => items.FirstOrDefault();

    /// <summary>LINQ's Single: the one item; none, or more than one, throws.</summary>
    /// <code>
    /// [7] -- Single() --> 7
    /// [7, 8] -- Single() --> throws InvalidOperationException
    /// Empty -- Single() --> throws InvalidOperationException
    /// </code>
    public static T Single<T>(IEnumerable<T> items) => items.Single();

    /// <summary>LINQ's Any: whether some item passes. CEL's exists agrees, and so does an empty list: nothing passes.</summary>
    /// <code>
    /// [1, 2, 3] -- Any(x => x > 2) --> true
    /// [1, 2, 3] -- Any(x => x > 2) --> [1, 2, 3].exists(x, x > 2)
    /// Empty -- Any(x => x > 2) --> false
    /// </code>
    public static bool Any<T>(IEnumerable<T> items, Func<T, bool> test) => items.Any(test);

    /// <summary>LINQ's All: whether every item passes. CEL's all agrees, and both say an empty list passes.</summary>
    /// <code>
    /// [1, 2, 3] -- All(x => x > 0) --> true
    /// [1, 2, 3] -- All(x => x > 1) --> [1, 2, 3].all(x, x > 1)
    /// Empty -- All(x => x > 0) --> true
    /// </code>
    public static bool All<T>(IEnumerable<T> items, Func<T, bool> test) => items.All(test);

    /// <summary>LINQ's Count: how many items. CEL's size agrees.</summary>
    /// <code>
    /// [4, 5, 6] -- Count() --> 3
    /// [4, 5, 6] -- Count() --> size([4, 5, 6])
    /// Empty -- Count() --> 0
    /// </code>
    public static int Count<T>(IEnumerable<T> items) => items.Count();

    /// <summary>LINQ's OrderBy: sorted by a key, stable: items with equal keys keep their order.</summary>
    /// <code>
    /// ["bb", "a", "cc", "d"] -- OrderBy(s => size(s)) --> ["a", "d", "bb", "cc"]
    /// </code>
    /// <code lang="pending">
    /// [3, 1, 2] -- OrderBy(x => x) --> [1, 2, 3]
    /// </code>
    public static IEnumerable<T> OrderBy<T, TKey>(IEnumerable<T> items, Func<T, TKey> key) => items.OrderBy(key);

    /// <summary>LINQ's Distinct: each item once, first sighting first.</summary>
    /// <code>
    /// [1, 2, 1, 3, 2] -- Distinct() --> [1, 2, 3]
    /// </code>
    public static IEnumerable<T> Distinct<T>(IEnumerable<T> items) => items.Distinct();

    /// <summary>LINQ's GroupBy, counted: how many items share each key, keys in order of first sighting.</summary>
    /// <code>
    /// [1, 2, 3, 4, 5] -- CountBy(x => x % 2) --> {1: 3, 0: 2}
    /// ["fig", "kiwi", "pear", "plum"] -- CountBy(s => size(s)) --> {3: 1, 4: 3}
    /// </code>
    /// <code lang="pending">
    /// ["apple", "avocado", "banana"] -- CountBy(s => s.substring(0, 1)) --> {"a": 2, "b": 1}
    /// </code>
    public static Dictionary<TKey, int> CountBy<T, TKey>(IEnumerable<T> items, Func<T, TKey> key)
        where TKey : notnull => items.GroupBy(key).ToDictionary(static g => g.Key, static g => g.Count());

    /// <summary>LINQ's Aggregate: folds the items from a seed, left to right.</summary>
    /// <code>
    /// [1, 2, 3] -- Aggregate(10, (acc, x) => acc + x) --> 16
    /// ["a", "b", "c"] -- Aggregate("", (acc, s) => acc + s) --> "abc"
    /// Empty -- Aggregate(10, (acc, x) => acc + x) --> 10
    /// </code>
    public static TAcc Aggregate<T, TAcc>(IEnumerable<T> items, TAcc seed, Func<TAcc, T, TAcc> step) => items.Aggregate(seed, step);

    /// <summary>LINQ's Zip: pairs items by position and stops at the shorter sequence.</summary>
    /// <code>
    /// [1, 2, 3], [10, 20] -- Zip((a, b) => a + b) --> [11, 22]
    /// </code>
    public static IEnumerable<TOut> Zip<TA, TB, TOut>(IEnumerable<TA> first, IEnumerable<TB> second, Func<TA, TB, TOut> pair) =>
        first.Zip(second, pair);

    /// <summary>LINQ's SelectMany: each item's sequence, flattened in order.</summary>
    /// <code>
    /// [1, 2, 3] -- SelectMany(x => [x, x * 10]) --> [1, 10, 2, 20, 3, 30]
    /// [[1], [], [2, 3]] -- SelectMany(xs => xs) --> [1, 2, 3]
    /// </code>
    public static IEnumerable<TOut> SelectMany<T, TOut>(IEnumerable<T> items, Func<T, IEnumerable<TOut>> expand) => items.SelectMany(expand);

    /// <summary>
    /// LINQ's deferred execution: Select runs nothing until its result is enumerated. Taken, it maps only the items it
    /// needs.
    /// </summary>
    /// <code>
    /// (twice = x => x * 2)
    /// [1, 2, 3], 0 -- Take(twice) --> []    (twice not called)
    /// </code>
    /// <code lang="pending">
    /// (twice = x => x * 2)
    /// [1, 2, 3], 2 -- Take(twice) --> [2, 4]
    /// [1, 2, 3], 2 -- Take(twice) --> twice(2) runs
    /// </code>
    public static List<TOut> Take<T, TOut>(IEnumerable<T> items, int count, Func<T, TOut> map) => [.. items.Select(map).Take(count)];

    /// <summary>
    /// A lazy Select, returned unenumerated: nothing is mapped until someone enumerates it. Comparing the value enumerates
    /// it; a <c>runs</c> outcome does not, so the pending claim fails with "twice was not called": deferred execution.
    /// </summary>
    /// <code>
    /// (twice = x => x * 2)
    /// [1, 2, 3] -- Lazily(twice) --> [2, 4, 6]
    /// </code>
    /// <code lang="pending">
    /// (twice = x => x * 2)
    /// [1, 2, 3] -- Lazily(twice) --> twice(3) runs
    /// </code>
    public static IEnumerable<TOut> Lazily<T, TOut>(IEnumerable<T> items, Func<T, TOut> map) => items.Select(map);
}
