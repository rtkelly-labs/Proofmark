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
    private readonly ArrayPool<T> _pool;
    private int _count;

    public PooledBuffer(int capacity = 16) : this(capacity, ArrayPool<T>.Shared)
    {
    }

    internal PooledBuffer(int capacity, ArrayPool<T> pool)
    {
        _span = default;
        _rented = null;
        _initialCapacity = Math.Min(Math.Max(1, capacity), Array.MaxLength);
        _pool = pool;
        _count = 0;
    }

    public readonly int Count => _count;

    public readonly ReadOnlySpan<T> AsSpan() => _span[.._count];

    public void Add(T item)
    {
        if (_count == _span.Length)
        {
            var requested = (int)Math.Min(Math.Max((long)_initialCapacity, (long)_span.Length * 2), Array.MaxLength);
            var grown = _pool.Rent(requested);
            _span[.._count].CopyTo(grown);
            var previous = _rented;
            _rented = grown;
            _span = grown;
            if (previous is not null)
            {
                Clear(previous, _count);
                _pool.Return(previous, clearArray: false);
            }
        }
        _span[_count++] = item;
    }

    public readonly T[] ToArray() => _span[.._count].ToArray();

    public readonly IReadOnlyList<T> ToReadOnlyList() => ToArray();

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
            _pool.Return(rented, clearArray: false);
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
    private const int MaxArrayLength = 0X7FFFFFC7;
    private readonly int _initialCapacity;
    private T[] _items;
    private int _count;

    public PooledBuffer(int capacity = 16)
    {
        _initialCapacity = Math.Min(Math.Max(1, capacity), MaxArrayLength);
        _items = [];
        _count = 0;
    }

    public readonly int Count => _count;

    public void Add(T item)
    {
        if (_count == _items.Length)
        {
            var next = (int)Math.Min(Math.Max((long)_initialCapacity, (long)_items.Length * 2), MaxArrayLength);
            Array.Resize(ref _items, next);
        }
        _items[_count++] = item;
    }

    public readonly T[] ToArray()
    {
        var result = new T[_count];
        Array.Copy(_items, result, _count);
        return result;
    }

    public readonly IReadOnlyList<T> ToReadOnlyList() => new ArraySegment<T>(_items, 0, _count);

    public void Dispose()
    {
        _items = [];
        _count = 0;
    }
#endif
}
