using System.Buffers;
using Xunit;

namespace Proofmark.Oracle.Tests;

internal sealed class TrackingArrayPool<T>(T poison) : ArrayPool<T>
{
    private readonly HashSet<object> _outstanding = new(ReferenceEqualityComparer.Instance);
    private readonly List<T[]> _returned = [];

    public int Rents { get; private set; }

    public int Returns { get; private set; }

    public int Outstanding => _outstanding.Count;

    public IReadOnlyList<T[]> Returned => _returned;

    public override T[] Rent(int minimumLength)
    {
        var array = new T[minimumLength];
        _ = _outstanding.Add(array);
        Rents++;
        return array;
    }

    public override void Return(T[] array, bool clearArray = false)
    {
        if (!_outstanding.Remove(array))
        {
            throw new InvalidOperationException("An array was returned twice or was never rented by this pool.");
        }

        Returns++;
        _returned.Add(array);
        if (clearArray)
        {
            Array.Clear(array, 0, array.Length);
        }

        Array.Fill(array, poison);
    }
}

public sealed class StateStackTests
{
    [Fact]
    public void Stackalloc_only_never_rents_and_keeps_its_copy()
    {
        var pool = new TrackingArrayPool<int>(int.MinValue);
        Span<int> initial = stackalloc int[512];
        int[] snapshot;
        {
            using var states = new StateStack(initial, pool);
            for (var i = 0; i < 32; i++)
            {
                states.Push(i);
            }

            Assert.Equal(32, states.AsSpan().Length);
            Assert.Equal(31, states.Top);
            snapshot = states.ToArray();
        }

        Assert.Equal(0, pool.Rents);
        Assert.Equal(0, pool.Outstanding);
        Assert.Equal(Enumerable.Range(0, 32), snapshot);
    }

    [Fact]
    public void Single_growth_returns_once_and_is_poisoned_after_copying()
    {
        var pool = new TrackingArrayPool<int>(int.MinValue);
        Span<int> initial = stackalloc int[512];
        int[] snapshot;
        {
            using var states = new StateStack(initial, pool);
            for (var i = 0; i < 513; i++)
            {
                states.Push(i);
            }

            Assert.Equal(1, pool.Rents);
            Assert.Equal(1, pool.Outstanding);
            snapshot = states.ToArray();
        }

        Assert.Equal(1, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
        Assert.Equal(Enumerable.Range(0, 513), snapshot);
        Assert.All(pool.Returned.Single(), value => Assert.Equal(int.MinValue, value));
    }

    [Fact]
    public void Multi_growth_returns_each_previous_buffer_and_keeps_snapshots()
    {
        var pool = new TrackingArrayPool<int>(int.MinValue);
        Span<int> initial = stackalloc int[512];
        int[] first;
        int[] second;
        int[] last;
        {
            using var states = new StateStack(initial, pool);
            for (var i = 0; i < 513; i++)
            {
                states.Push(i);
            }

            first = states.ToArray();
            for (var i = 513; i < 2_049; i++)
            {
                states.Push(i);
            }

            second = states.ToArray();
            for (var i = 2_049; i < 3_000; i++)
            {
                states.Push(i);
            }

            last = states.ToArray();
            Assert.Equal(3, pool.Rents);
            Assert.Equal(2, pool.Returns);
            Assert.Equal(1, pool.Outstanding);
        }

        Assert.Equal(3, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
        Assert.Equal(Enumerable.Range(0, 513), first);
        Assert.Equal(Enumerable.Range(0, 2_049), second);
        Assert.Equal(Enumerable.Range(0, 3_000), last);
        Assert.Equal(3, pool.Returned.Count);
        Assert.All(pool.Returned, array => Assert.All(array, value => Assert.Equal(int.MinValue, value)));
    }

    [Fact]
    public void An_exception_inside_the_using_scope_still_returns_the_rented_buffer()
    {
        var pool = new TrackingArrayPool<int>(int.MinValue);

        _ = Assert.Throws<InvalidOperationException>(() => ThrowAfterGrowth(pool));

        Assert.Equal(1, pool.Rents);
        Assert.Equal(1, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
        Assert.All(pool.Returned.Single(), value => Assert.Equal(int.MinValue, value));
    }

    [Fact]
    public void Tracking_pool_rejects_unknown_and_double_returns()
    {
        var pool = new TrackingArrayPool<int>(int.MinValue);
        var rented = pool.Rent(4);

        pool.Return(rented);

        _ = Assert.Throws<InvalidOperationException>(() => pool.Return(rented));
        _ = Assert.Throws<InvalidOperationException>(() => pool.Return(new int[4]));
    }

    [Fact]
    public void RemoveLast_trims_only_the_written_count()
    {
        var pool = new TrackingArrayPool<int>(int.MinValue);
        Span<int> initial = stackalloc int[512];
        using var states = new StateStack(initial, pool);
        for (var i = 0; i < 10; i++)
        {
            states.Push(i);
        }

        states.RemoveLast(3);

        Assert.Equal(Enumerable.Range(0, 7), states.ToArray());
        Assert.Equal(0, pool.Rents);
    }

    private static void ThrowAfterGrowth(TrackingArrayPool<int> pool)
    {
        Span<int> initial = stackalloc int[512];
        using var states = new StateStack(initial, pool);
        for (var i = 0; i < 513; i++)
        {
            states.Push(i);
        }

        throw new InvalidOperationException("stop before dispose");
    }
}
