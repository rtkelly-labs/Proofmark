using Proofmark.Backends.Binding;
using Proofmark.Backends.Protocol;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Backends.Tests;

/// <summary>Which types take which values, and which overload a call's arguments pick, with no backend in between.</summary>
public sealed class Fitting
{
    private static readonly HostValue Cart = new ObjectValue("o1", "shop.Cart", null);

    [Theory]
    [InlineData("int")]
    [InlineData("uint")]
    [InlineData("double")]
    [InlineData("bool")]
    [InlineData("string")]
    [InlineData("bytes")]
    [InlineData("timestamp")]
    [InlineData("duration")]
    [InlineData("list(int)")]
    [InlineData("map(string, int)")]
    [InlineData("function(int) -> int")]
    public void An_object_fits_no_type_of_cel_s_own(string type) => Assert.Null(ArgumentFit.Convert(Cart, HostType.Parse(type)!));

    [Theory]
    [InlineData("shop.Cart", 3)]
    [InlineData("shop.Basket", 1)]
    [InlineData("Job", 1)]
    [InlineData("Cart", 1)]
    [InlineData("Order", 1)]
    [InlineData("Basket", 1)]
    [InlineData("Shipment", 1)]
    [InlineData("Warehouse", 1)]
    [InlineData("dyn", 1)]
    public void An_object_fits_its_own_type_best(string type, int score) => Assert.Equal(score, ArgumentFit.Convert(Cart, HostType.Parse(type)!)!.Value.Score);

    [Theory]
    [InlineData("function() -> int", null, true)]
    [InlineData("function", 2, true)]
    [InlineData("function(int, int)", 2, true)]
    [InlineData("function(int)", 2, false)]
    [InlineData("int", 2, false)]
    public void A_function_fits_by_how_many_arguments_it_takes(string type, int? arity, bool fits) =>
        Assert.Equal(fits, ArgumentFit.Convert(new FunctionValue(new Closure("f1", arity, static _ => CelValue.Null)), HostType.Parse(type)!) is not null);

    [Theory]
    [InlineData(true, "int", false)]
    [InlineData(true, "uint", false)]
    [InlineData(true, "double", false)]
    [InlineData(true, "string", false)]
    [InlineData(true, "bytes", false)]
    [InlineData(true, "timestamp", false)]
    [InlineData(true, "duration", false)]
    [InlineData(true, "bool", true)]
    [InlineData(null, "int", false)]
    [InlineData(null, "int?", true)]
    public void A_value_fits_the_types_that_hold_it(bool? value, string type, bool fits) =>
        Assert.Equal(fits, ArgumentFit.Convert(value is { } truth ? new CelValue(Value.Of(truth)) : CelValue.Null, HostType.Parse(type)!) is not null);

    [Theory]
    [InlineData("list(shop.Cart)", true, false)]
    [InlineData("map(string, shop.Cart)", false, true)]
    [InlineData("int", false, false)]
    [InlineData("shop.Cart", false, false)]
    public void A_list_or_a_map_of_objects_fits_its_own_type_only(string type, bool list, bool map)
    {
        var named = HostValue.Map([new(new CelValue(Value.Of("a")), Cart)]);

        Assert.Equal((list, map), (ArgumentFit.Convert(HostValue.List([Cart]), HostType.Parse(type)!) is not null, ArgumentFit.Convert(named, HostType.Parse(type)!) is not null));
    }

    [Fact]
    public void The_closest_overload_wins_over_two_that_tie_below_it()
    {
        var member = new HostMember("F", [Taking("double"), Taking("double"), Taking("int"), Taking("dyn"), Taking("string")]);

        Assert.Equal(2, ArgumentFit.Fit(member, [new Argument(null, new CelValue(Value.Of(1L)))], member.Overloads, documented: true).Overload);
    }

    [Fact]
    public void Two_that_tie_are_ambiguous_whatever_fits_less_well()
    {
        var member = new HostMember("F", [Taking("int"), Taking("int"), Taking("dyn")]);

        Assert.Equal("PM1006", Assert.Throws<ClaimRefusedException>(() => ArgumentFit.Fit(member, [new Argument(null, new CelValue(Value.Of(1L)))], member.Overloads, documented: true)).Code);
    }

    private static HostSignature Taking(string type) => new([new HostParameter("x", HostType.Parse(type)!, false, false, false)], HostType.Dyn);
}
