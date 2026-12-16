using System.Globalization;
using Proofmark.Testing.Fakes;
using Xunit;

namespace Proofmark.Generator.Tests.Fakes;

/// <summary>
/// A fake answers only the calls an exact <c>Given</c> covers; any other call fails, naming the nearest conditions.
/// </summary>
public sealed class FakesFromConditions
{
    private static readonly FakeCondition StockTea = new("Stock", "Stock(\"tea\")");

    [Fact]
    public void An_uncovered_call_names_the_conditions_for_its_member()
    {
        var inventory = new FakeRecord("_inventory", StockTea, new FakeCondition("Reserve", "Reserve(\"tea\", 1)"));

        var failure = inventory.Uncovered(inventory.Record("Stock", "mug"));

        Assert.Equal("PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")", failure.Message);
    }

    [Fact]
    public void An_uncovered_member_names_every_condition()
    {
        var inventory = new FakeRecord("_inventory", StockTea, new FakeCondition("Stock", "Stock(\"milk\")"));

        var failure = inventory.Uncovered(inventory.Record("Reserve", "tea", 2));

        Assert.Equal(
            "PM0801 _inventory.Reserve(\"tea\", 2) has no Given; no condition names Reserve, and the conditions cover "
            + "Stock(\"tea\") and Stock(\"milk\")",
            failure.Message);
    }

    [Fact]
    public void A_fake_no_Given_names_says_so()
    {
        var payments = new FakeRecord("_payments");

        var failure = payments.Uncovered(payments.Record("Charge", "card", 120));

        Assert.Equal("PM0801 _payments.Charge(\"card\", 120) has no Given, and no Given names _payments", failure.Message);
    }

    [Fact]
    public void At_most_ten_conditions_are_named()
    {
        var conditions = Enumerable.Range(1, 13)
            .Select(item => new FakeCondition("Stock", $"Stock({item.ToString(CultureInfo.InvariantCulture)})"))
            .ToArray();
        var inventory = new FakeRecord("_inventory", conditions);

        var failure = inventory.Uncovered(inventory.Record("Stock", 99));

        Assert.Equal(
            "PM0801 _inventory.Stock(99) has no Given; the conditions cover Stock(1), Stock(2), Stock(3), Stock(4), "
            + "Stock(5), Stock(6), Stock(7), Stock(8), Stock(9), Stock(10) and 3 more",
            failure.Message);
    }

    [Fact]
    public void An_uncovered_call_fails_verification_even_when_the_code_under_test_swallows_it()
    {
        var inventory = new FakeRecord("_inventory", StockTea);
        _ = inventory.Uncovered(inventory.Record("Stock", "mug"));
        _ = inventory.Uncovered(inventory.Record("Stock", "cup"));

        var failure = Assert.Throws<FakeCallException>(inventory.Verify);

        Assert.Equal("PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")", failure.Message);
    }

    [Fact]
    public void Verification_holds_when_every_call_was_covered()
    {
        var inventory = new FakeRecord("_inventory", StockTea);
        _ = inventory.Record("Stock", "tea");

        inventory.Verify();

        var call = Assert.Single(inventory.Calls);
        Assert.Equal("Stock", call.Member);
        Assert.Equal(["tea"], call.Arguments);
        Assert.Equal("Stock", Assert.Single(inventory.Conditions).Member);
        Assert.Equal("_inventory", inventory.Name);
    }

    [Theory]
    [InlineData(null, "null")]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    [InlineData(1.5, "1.5")]
    [InlineData("a\"b\\c\nd\re\tf", "\"a\\\"b\\\\c\\nd\\re\\tf\"")]
    [InlineData('x', "x")]
    public void Arguments_show_in_house_notation(object? value, string shown) =>
        Assert.Equal($"Pick({shown})", new FakeRecord("_x").Record("Pick", value).ToString());

    [Fact]
    public void Any_other_value_shows_as_its_text() =>
        Assert.Equal("Pick(card 4242)", new FakeRecord("_x").Record("Pick", new Card()).ToString());

    [Fact]
    public void A_value_with_no_text_shows_as_nothing() =>
        Assert.Equal("Pick()", new FakeRecord("_x").Record("Pick", new Silent()).ToString());

    [Fact]
    public void Exceptions_carry_their_verdict()
    {
        var inner = new InvalidOperationException("inner");

        Assert.Equal("Exception of type 'Proofmark.Testing.Fakes.FakeCallException' was thrown.", new FakeCallException().Message);
        Assert.Same(inner, new FakeCallException("PM0801 x", inner).InnerException);
    }

    private sealed class Card
    {
        public override string ToString() => "card 4242";
    }

    private sealed class Silent
    {
        public override string? ToString() => null;
    }
}
