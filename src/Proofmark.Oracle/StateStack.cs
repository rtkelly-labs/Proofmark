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

    public StateStack(Span<int> initial)
    {
        _span = initial;
        _count = 0;
        _rented = null;
    }

    public readonly int Top => _span[_count - 1];

    public readonly Span<int> AsSpan() => _span[.._count];

    public readonly int[] ToArray() => _span[.._count].ToArray();

    public void Push(int state)
    {
        if (_count == _span.Length)
        {
            var grown = ArrayPool<int>.Shared.Rent(Math.Max(2, _span.Length * 2));
            _span[.._count].CopyTo(grown);
            if (_rented is { } previous)
            {
                ArrayPool<int>.Shared.Return(previous, clearArray: false);
            }
            _rented = grown;
            _span = grown;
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
            ArrayPool<int>.Shared.Return(rented, clearArray: false);
        }
    }
}
