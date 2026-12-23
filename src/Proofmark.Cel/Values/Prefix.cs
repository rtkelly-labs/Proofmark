namespace Proofmark.Values;

/// <summary>
/// The first items of a buffer, as many as it held when the view was made; read-only. A buffer only ever grows at its
/// end, and only through a view that is the whole of it, for the evaluation run that owns it (<see cref="Owner"/>), so
/// every view keeps its own items. Lists and maps built by a loop of joins or inserts share one buffer this way.
/// </summary>
internal sealed class Prefix<T>(IList<T> buffer, object? owner) : IReadOnlyList<T>
{
    public IList<T> Buffer { get; } = buffer;

    /// <summary>The run that may append, or <c>null</c> when none may.</summary>
    public object? Owner { get; } = owner;

    public int Count { get; } = buffer.Count;

    public T this[int index] => (uint)index < (uint)Count ? Buffer[index] : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Whether <paramref name="owner"/>'s run may append to the buffer through this view: it is the whole buffer.</summary>
    public bool IsWholeFor(object owner) => ReferenceEquals(Owner, owner) && Count == Buffer.Count;

    public IEnumerator<T> GetEnumerator()
    {
        for (var i = 0; i < Count; i++)
        {
            yield return Buffer[i];
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
