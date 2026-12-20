using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Runtime;

/// <summary>
/// A registered projection is how claims compare and describe a type: two values whose own <c>Equals</c> differs
/// compare equal when their projections do, at any depth, and a failure writes the projection.
/// </summary>
public sealed class Projections
{
    static Projections() => ClaimProjections.Register<Errors>(errors => errors.Items.ToList());

    [Fact]
    public void A_registered_type_compares_and_describes_as_its_projection()
    {
        var (sold, again) = (new Errors(["sold out"]), new Errors(["sold out"]));

        Assert.False(sold.Equals(again));
        Assert.True(ClaimEquality.Equal(sold, again));
        Assert.True(ClaimEquality.Equal(new[] { sold }, new List<Errors> { again }));
        Assert.True(ClaimEquality.Equal(new List<string> { "sold out" }, sold));
        Assert.False(ClaimEquality.Equal(sold, new Errors(["declined"])));
        Assert.Equal("[\"sold out\"]", Notation.Describe(sold));
        Assert.Equal("Proofmark.Generator.Tests.Runtime.Projections+Unregistered", Notation.Describe(new Unregistered()));
        Assert.Null(ClaimProjections.Project(null));
    }

    [Fact]
    public void A_null_projection_is_refused() =>
        Assert.Equal("projection", Assert.Throws<ArgumentNullException>(() => ClaimProjections.Register<Unregistered>(null!)).ParamName);

    /// <summary>A value holding an array, whose own Equals compares the array by reference.</summary>
    private readonly struct Errors(string[] items)
    {
        public string[] Items { get; } = items;
    }

    [Fact]
    public void A_projection_is_marked_on_a_method()
    {
        var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(typeof(ProofmarkProjectionAttribute), typeof(AttributeUsageAttribute))!;

        _ = Assert.IsType<ProofmarkProjectionAttribute>(new ProofmarkProjectionAttribute(), exactMatch: false);
        Assert.Equal((AttributeTargets.Method, false), (usage.ValidOn, usage.AllowMultiple));
    }

    private sealed class Unregistered;
}
