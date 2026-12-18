using System.Collections;
using Proofmark.Scenarios.Common;
using Xunit;

namespace Proofmark.Scenarios.Tests.Model;

/// <summary>Lists in Proofmark's trees and records compare by value, so equal specs give equal models.</summary>
public sealed class ValueEquality
{
    [Fact]
    public void Lists_with_equal_items_in_order_are_equal()
    {
        var list = EquatableList.Of(["a", null, "b"]);

        Assert.True(list.Equals(EquatableList.Of(["a", null, "b"])));
        Assert.Equal(list.GetHashCode(), EquatableList.Of(["a", null, "b"]).GetHashCode());
    }

    [Theory]
    [InlineData("a,b", "a")]
    [InlineData("a,b", "b,a")]
    public void Lists_that_differ_are_not_equal(string left, string right) =>
        Assert.False(EquatableList.Of(left.Split(',')).Equals(EquatableList.Of(right.Split(','))));

    [Fact]
    public void A_list_is_not_equal_to_null_or_another_list_type()
    {
        var list = EquatableList.Of(["a"]);

        Assert.False(list.Equals(null));
        Assert.False(list.Equals(new List<string> { "a" }));
    }

    [Fact]
    public void A_list_enumerates_its_items()
    {
        var items = new List<object?>();
        var enumerator = ((IEnumerable)EquatableList.Of(["a", "b"])).GetEnumerator();
        while (enumerator.MoveNext())
        {
            items.Add(enumerator.Current);
        }

        Assert.Equal(["a", "b"], items);
    }
}
