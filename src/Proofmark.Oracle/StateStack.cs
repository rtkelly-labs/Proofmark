using System.Buffers;
namespace Proofmark.Oracle;

/// <summary>
/// A state stack over caller-stack storage: the parser and lookahead probes keep their first 512 states on the stack,
/// and only a deeper parse rents from <see cref="ArrayPool{T}.Shared"/>.
/// </summary>
internal ref struct StateStack
{
    private Span<int> _span;
    private int _count;
    private int[]? _rented;
    private readonly ArrayPool<int> _pool;

    public StateStack(Span<int> initial) : this(initial, ArrayPool<int>.Shared)
    {
    }

    internal StateStack(Span<int> initial, ArrayPool<int> pool)
    {
        _span = initial;
        _count = 0;
        _rented = null;
        _pool = pool;
    }

    public readonly int Top => _span[_count - 1];

    public readonly Span<int> AsSpan() => _span[.._count];

    public readonly int[] ToArray() => _span[.._count].ToArray();

    public void Push(int state)
    {
        if (_count == _span.Length)
        {
            var requested = (int)Math.Min(Math.Max(2L, (long)_span.Length * 2), Array.MaxLength);
            var grown = _pool.Rent(requested);
            _span[.._count].CopyTo(grown);
            var previous = _rented;
            _rented = grown;
            _span = grown;
            if (previous is not null)
            {
                _pool.Return(previous, clearArray: false);
            }
        }
        _span[_count++] = state;
    }

    public void RemoveLast(int count) => _count -= count;

    public void Dispose()
    {
        var rented = _rented;
        _rented = null;
        _span = default;
        _count = 0;
        if (rented is not null)
        {
            _pool.Return(rented, clearArray: false);
        }
    }
}
