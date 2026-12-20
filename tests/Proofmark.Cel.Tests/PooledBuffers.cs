using System.Buffers;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Threading.Tasks;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

public sealed class PooledBufferTests
{
    [Fact]
    public void An_empty_buffer_does_not_rent_and_disposes_idempotently()
    {
        var empty = new PooledBuffer<string>(0);
        Assert.Equal(0, empty.Count);
        Assert.Empty(empty.ToArray());
        Assert.Empty(empty.ToReadOnlyList());
        empty.Dispose();
        empty.Dispose();
    }

    [Fact]
    public void A_reference_buffer_grows_and_clears_only_its_written_prefix()
    {
        var buffer = new PooledBuffer<string>(2);
        for (var i = 0; i < 40; i++)
        {
            buffer.Add("item" + i.ToString(CultureInfo.InvariantCulture));
        }

        Assert.Equal(40, buffer.Count);
        var items = buffer.ToArray();
        Assert.Equal(40, items.Length);
        Assert.Equal("item39", items[39]);
        Assert.Equal(items, buffer.ToReadOnlyList());
        buffer.Dispose();
        buffer.Dispose();
    }

    [Fact]
    public void A_value_buffer_grows_without_reference_clearing()
    {
        var buffer = new PooledBuffer<int>(2);
        for (var i = 0; i < 40; i++)
        {
            buffer.Add(i);
        }

        Assert.Equal(40, buffer.Count);
        Assert.Equal(Enumerable.Range(0, 40), buffer.ToArray());
        Assert.Equal(Enumerable.Range(0, 40), buffer.ToReadOnlyList());
        buffer.Dispose();
        buffer.Dispose();
    }

    [Fact]
    public void Parallel_lexing_keeps_distinct_string_literals_intact()
    {
        var texts = Enumerable.Range(0, 16).Select(static i =>
        {
            var lines = Enumerable.Range(0, 35).Select(static j => $"x + \"literal-{j}\"");
            return string.Join(" + ", lines) + $" + \"tail-{i}\"";
        }).ToArray();
        var expected = texts.Select(static text => Lexer.Tokenize(new Source(text))).ToArray();

        _ = Parallel.For(0, 128, i =>
        {
            var index = i % texts.Length;
            var actual = Lexer.Tokenize(new Source(texts[index]));
            Assert.Equal(expected[index].Tokens, actual.Tokens);
            Assert.Equal(expected[index].Diagnostics, actual.Diagnostics);
            Assert.Equal($"\"tail-{index}\"", actual.Tokens[actual.Tokens.Count - 2].Text);
        });
    }

#if NET && !PROOFMARK_NETSTANDARD_ASSETS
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
    public void Empty_buffer_never_rents_and_disposes_idempotently()
    {
        var pool = new TrackingArrayPool<string>("POISON");
        var buffer = new PooledBuffer<string>(1, pool);
        Assert.Equal(0, buffer.Count);
        Assert.Empty(buffer.ToArray());
        Assert.Empty(buffer.ToReadOnlyList());
        buffer.Dispose();
        buffer.Dispose();
        Assert.Equal(0, pool.Rents);
        Assert.Equal(0, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
    }

    [Fact]
    public void One_rent_returns_a_cleared_buffer_and_keeps_escaped_copies()
    {
        var pool = new TrackingArrayPool<string>("POISON")
        {
            OnReturn = static array => Assert.All(array, slot => Assert.Equal(default, slot)),
        };
        string[] snapshot;
        IReadOnlyList<string> view;
        {
            using var buffer = new PooledBuffer<string>(1, pool);
            buffer.Add("hello");
            Assert.Equal(1, pool.Rents);
            Assert.Equal(1, pool.Outstanding);
            snapshot = buffer.ToArray();
            view = buffer.ToReadOnlyList();
        }

        Assert.Equal(1, pool.Rents);
        Assert.Equal(1, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
        Assert.Equal(["hello"], snapshot);
        Assert.Equal(["hello"], view);
        Assert.Equal("hello", view[0]);
        Assert.All(pool.Returned.Single(), value => Assert.Equal("POISON", value));
    }

    [Fact]
    public void Multi_growth_returns_each_intermediate_buffer_cleared_and_keeps_snapshots()
    {
        var pool = new TrackingArrayPool<string>("POISON")
        {
            OnReturn = static array => Assert.All(array, slot => Assert.Equal(default, slot)),
        };
        var expected = Enumerable.Range(0, 40).Select(static i => "item" + i.ToString(CultureInfo.InvariantCulture)).ToArray();
        string[] intermediate;
        string[] snapshot;
        IReadOnlyList<string> view;
        {
            using var buffer = new PooledBuffer<string>(1, pool);
            for (var i = 0; i < 5; i++)
            {
                buffer.Add(expected[i]);
            }

            intermediate = buffer.ToArray();
            for (var i = 5; i < expected.Length; i++)
            {
                buffer.Add(expected[i]);
            }

            snapshot = buffer.ToArray();
            view = buffer.ToReadOnlyList();
            Assert.Equal(expected, snapshot);
            Assert.True(pool.Rents >= 5);
            Assert.Equal(1, pool.Outstanding);
        }

        Assert.Equal(pool.Rents, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
        Assert.Equal(expected[..5], intermediate);
        Assert.Equal(expected, snapshot);
        Assert.Equal(expected, view);
        Assert.All(pool.Returned, array => Assert.All(array, value => Assert.Equal("POISON", value)));
    }

    [Fact]
    public void Value_type_buffers_skip_clearing_and_return_every_rented_buffer()
    {
        var pool = new TrackingArrayPool<int>(int.MinValue)
        {
            OnReturn = static array => Assert.NotEqual(0, array[0]),
        };
        int[] snapshot;
        {
            using var buffer = new PooledBuffer<int>(1, pool);
            for (var i = 1; i <= 40; i++)
            {
                buffer.Add(i);
            }

            snapshot = buffer.ToArray();
        }

        Assert.Equal(Enumerable.Range(1, 40), snapshot);
        Assert.Equal(pool.Rents, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
        Assert.All(pool.Returned, array => Assert.All(array, value => Assert.Equal(int.MinValue, value)));
    }

    [Fact]
    public void Rented_capacity_larger_than_requested_is_never_assumed()
    {
        var pool = new TrackingArrayPool<string>("POISON", extra: 5)
        {
            OnReturn = static array => Assert.All(array, slot => Assert.Equal(default, slot)),
        };
        using (var buffer = new PooledBuffer<string>(3, pool))
        {
            buffer.Add("a");
            buffer.Add("b");
            Assert.Equal(2, buffer.Count);
            Assert.Equal(["a", "b"], buffer.ToArray());
            Assert.Equal(["a", "b"], buffer.ToReadOnlyList());
        }

        Assert.Equal(pool.Rents, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
    }

    [Fact]
    public void Mid_run_exception_still_returns_the_rented_buffer()
    {
        var pool = new TrackingArrayPool<string>("POISON")
        {
            OnReturn = static array => Assert.All(array, slot => Assert.Equal(default, slot)),
        };

        _ = Assert.Throws<InvalidOperationException>(() => ThrowAfterGrowth(pool));

        Assert.True(pool.Rents >= 5);
        Assert.Equal(pool.Rents, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
        Assert.All(pool.Returned, array => Assert.All(array, value => Assert.Equal("POISON", value)));
    }

    [Fact]
    public void Token_literals_leave_no_residual_references_on_any_returned_array()
    {
        var poison = new Token(TokenKind.Unknown, new Span(-1, -1), "POISON", Value.Of("POISON"));
        var pool = new TrackingArrayPool<Token>(poison)
        {
            OnReturn = static array => Assert.All(array, slot => Assert.Equal(default, slot)),
        };
        var expected = Enumerable.Range(0, 40)
            .Select(static i => new Token(
                TokenKind.StringLiteral,
                new Span(i, i + 1),
                "literal-" + i.ToString(CultureInfo.InvariantCulture),
                Value.Of("literal-" + i.ToString(CultureInfo.InvariantCulture))))
            .ToArray();
        Token[] snapshot;
        IReadOnlyList<Token> view;
        {
            using var buffer = new PooledBuffer<Token>(1, pool);
            foreach (var token in expected)
            {
                buffer.Add(token);
            }

            snapshot = buffer.ToArray();
            view = buffer.ToReadOnlyList();
        }

        Assert.Equal(expected, snapshot);
        Assert.Equal(expected, view);
        Assert.Equal(pool.Rents, pool.Returns);
        Assert.Equal(0, pool.Outstanding);
        Assert.All(pool.Returned, array => Assert.All(array, value => Assert.Equal(poison, value)));
    }

    private static void ThrowAfterGrowth(TrackingArrayPool<string> pool)
    {
        using var buffer = new PooledBuffer<string>(1, pool);
        for (var i = 0; i < 20; i++)
        {
            buffer.Add("value" + i.ToString(CultureInfo.InvariantCulture));
        }

        throw new InvalidOperationException("stop before dispose");
    }
#endif
}

#if NET && !PROOFMARK_NETSTANDARD_ASSETS
internal sealed class TrackingArrayPool<T>(T poison, int extra = 0) : ArrayPool<T>
{
    private readonly HashSet<object> _outstanding = new(ReferenceEqualityComparer.Instance);
    private readonly List<T[]> _returned = [];

    public int Rents { get; private set; }

    public int Returns { get; private set; }

    public int Outstanding => _outstanding.Count;

    public IReadOnlyList<T[]> Returned => _returned;

    public Action<T[]>? OnReturn { get; set; }

    public override T[] Rent(int minimumLength)
    {
        var array = new T[minimumLength + extra];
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
        OnReturn?.Invoke(array);
        _returned.Add(array);
        if (clearArray)
        {
            Array.Clear(array, 0, array.Length);
        }

        Array.Fill(array, poison);
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PooledBufferSharedPoolAlone
{
    public const string Name = "PooledBuffer shared pool alone";
}

[Collection(PooledBufferSharedPoolAlone.Name)]
public sealed class ArrayPoolSharedPoolTests
{
    [Fact]
    public void Lexer_returns_every_shared_pool_buffer_on_success_and_error_inputs()
    {
        var inputs = new[]
        {
            string.Empty,
            "1 + 2 * 3",
            string.Join(" + ", Enumerable.Repeat("x", 400)),
            "\"unclosed + \\q",
            new string('(', 300) + "1",
            "{'a': 1, 'b': [2, 3], 'c': \"text\"}",
        };
        var listener = new ArrayPoolListener();
        try
        {
            listener.Recording = true;
            foreach (var input in inputs)
            {
                _ = Lexer.Tokenize(new Source(input));
            }
            listener.Recording = false;
        }
        finally
        {
            listener.Dispose();
        }

        Assert.True(listener.Rented > 0);
        Assert.False(listener.HasOutstanding, $"rented={listener.Rented} returned={listener.Returned} live={listener.LiveCount}");
        Assert.Equal(listener.Rented, listener.Returned);
    }

    private sealed class ArrayPoolListener : EventListener
    {
        private readonly HashSet<long> _live = new();
        public int Rented;
        public int Returned;
        public bool Recording;
        public int LiveCount => _live.Count;
        public bool HasOutstanding => _live.Count != 0;

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
            {
                EnableEvents(eventSource, EventLevel.Verbose, EventKeywords.All);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (!Recording)
            {
                return;
            }

            switch (eventData.EventId)
            {
                case 1:
                    Rented++;
                    _ = _live.Add(Key(eventData));
                    break;
                case 3:
                    if (_live.Remove(Key(eventData)))
                    {
                        Returned++;
                    }
                    break;
            }
        }

        private static long Key(EventWrittenEventArgs eventData) =>
            ((long)(int)eventData.Payload![2]! << 32) | (uint)(int)eventData.Payload![0]!;
    }
}
#endif
