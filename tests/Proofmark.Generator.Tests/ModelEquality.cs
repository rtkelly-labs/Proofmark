using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>Pipeline models compare by value, so the generator can cache them.</summary>
public sealed class ModelEquality
{
    [Fact]
    public void Equatable_arrays_compare_by_items()
    {
        var a = EquatableArray.Of(1, 2);

        Assert.True(a.Equals(EquatableArray.From([1, 2])));
        Assert.False(a.Equals(EquatableArray.Of(2, 1)));
        Assert.True(a.Equals((object)EquatableArray.Of(1, 2)));
        Assert.False(a.Equals("not an array"));
        Assert.False(EquatableArray<int>.Empty.Equals("not an array"));
        Assert.Equal(a.GetHashCode(), EquatableArray.Of(1, 2).GetHashCode());
        Assert.NotEqual(a.GetHashCode(), EquatableArray.Of(2, 1).GetHashCode());
        Assert.Equal([1, 2], a);
        Assert.Equal(2, a[1]);
        var untyped = ((System.Collections.IEnumerable)a).GetEnumerator();
        Assert.True(untyped.MoveNext());
        Assert.Equal(1, untyped.Current);
    }

    [Fact]
    public void A_default_array_is_empty()
    {
        EquatableArray<int> array = default;

        Assert.Empty(array);
        Assert.True(array.Equals(EquatableArray<int>.Empty));
        Assert.Equal(EquatableArray<int>.Empty.GetHashCode(), array.GetHashCode());
    }

    [Fact]
    public void A_spot_reads_as_a_compiler_location() =>
        Assert.Equal("Option.cs(21,13)", new SourceSpot("Option.cs", 21, 13).ToString());

    [Fact]
    public void Members_with_the_same_blocks_are_equal()
    {
        static DocMember Make() => new("M:A.B", DocMemberKind.Method, "B", new("a.cs", 1, 1),
            EquatableArray.Of(new DocBlock(null, EquatableArray.Of(new DocLine("a ──▶ b", "a ──▶ b", new("a.cs", 2, 5))))));

        Assert.Equal(Make(), Make());
        Assert.Equal(Make().GetHashCode(), Make().GetHashCode());
    }
}
