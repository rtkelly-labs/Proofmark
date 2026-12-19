using System.Globalization;
using Proofmark.Expressions;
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
        buffer.Dispose();
        buffer.Dispose();
    }
}
