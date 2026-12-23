using System.Collections;

namespace Proofmark.Scenarios.Common;

/// <summary>
/// The read-only list behind every list in Proofmark's trees and records. Two lists are equal when they hold equal
/// items in the same order, so records compare by value: <c>[a, b] == [a, b]</c>. A source generator relies on this
/// to cache what did not change.
/// </summary>
/// <typeparam name="T">The item type.</typeparam>
internal sealed class EquatableList<T> : IReadOnlyList<T>, IEquatable<EquatableList<T>>
{
    private readonly T[] _items;

    public EquatableList(IEnumerable<T> items) => _items = [.. items];

    public static EquatableList<T> Empty { get; } = new([]);

    public int Count => _items.Length;

    public T this[int index] => _items[index];

    public bool Equals(EquatableList<T>? other)
    {
        if (other is null || other.Count != Count)
        {
            return false;
        }

        for (var i = 0; i < _items.Length; i++)
        {
            if (!EqualityComparer<T>.Default.Equals(_items[i], other._items[i]))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as EquatableList<T>);

    // Stryker disable once all : GetHashCode only promises equal lists equal hashes, which any combination keeps.
    public override int GetHashCode()
    {
        var hash = 17;
        foreach (var item in _items)
        {
            hash = unchecked((hash * 31) + (item is null ? 0 : EqualityComparer<T>.Default.GetHashCode(item)));
        }

        return hash;
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Builds <see cref="EquatableList{T}"/> values.</summary>
internal static class EquatableList
{
    public static EquatableList<T> Of<T>(IEnumerable<T> items) =>
        items is EquatableList<T> existing ? existing
        : items is IReadOnlyCollection<T> { Count: 0 } ? EquatableList<T>.Empty
        : new(items);
}
