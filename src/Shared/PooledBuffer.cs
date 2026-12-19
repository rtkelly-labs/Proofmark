#if NET
using System.Buffers;
using System.Runtime.CompilerServices;
#endif

namespace Proofmark.Expressions;

/// <summary>
/// A growable scratch buffer that rents lazily, tracks only the written prefix, and returns idempotently. On .NET it
/// uses <c>Span&lt;T&gt;</c> and <c>ArrayPool&lt;T&gt;.Shared</c>; netstandard2.0 keeps the same API over a plain array.
/// </summary>
internal ref struct PooledBuffer<T>
{
#if NET
    private Span<T> _span;
    private T[]? _rented;
    private readonly int _initialCapacity;
    private int _count;

    public PooledBuffer(int capacity = 16)
    {
        _span = default;
        _rented = null;
        _initialCapacity = Math.Max(1, capacity);
        _count = 0;
    }

    public readonly int Count => _count;

    public void Add(T item)
    {
        if (_count == _span.Length)
        {
            var grown = ArrayPool<T>.Shared.Rent(Math.Max(_initialCapacity, _span.Length * 2));
            _span[.._count].CopyTo(grown);
            if (_rented is { } previous)
            {
                Clear(previous, _count);
                ArrayPool<T>.Shared.Return(previous, clearArray: false);
            }
            _rented = grown;
            _span = grown;
        }
        _span[_count++] = item;
    }

    public readonly T[] ToArray() => _span[.._count].ToArray();

    public void Dispose()
    {
        var rented = _rented;
        var count = _count;
        _rented = null;
        _span = default;
        _count = 0;
        if (rented is not null)
        {
            Clear(rented, count);
            ArrayPool<T>.Shared.Return(rented, clearArray: false);
        }
    }

    private static void Clear(T[] array, int count)
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            array.AsSpan(0, count).Clear();
        }
    }
#else
    private readonly int _initialCapacity;
    private T[] _items;
    private int _count;

    public PooledBuffer(int capacity = 16)
    {
        _initialCapacity = Math.Max(1, capacity);
        _items = [];
        _count = 0;
    }

    public readonly int Count => _count;

    public void Add(T item)
    {
        if (_count == _items.Length)
        {
            Array.Resize(ref _items, Math.Max(_initialCapacity, _items.Length * 2));
        }
        _items[_count++] = item;
    }

    public readonly T[] ToArray()
    {
        var result = new T[_count];
        Array.Copy(_items, result, _count);
        return result;
    }

    public void Dispose()
    {
        _items = [];
        _count = 0;
    }
#endif
}
