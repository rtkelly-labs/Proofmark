using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A number literal takes its place's type: a fractional literal where C# needs a decimal or a float is written for
/// it from the claim's own digits, one literal at a time, and one the place can't hold exactly stays PM0524.
/// </summary>
public sealed class PlacedLiterals
{
    /// <summary>An outcome takes the type of what the member gives: 2.5 is 2.5m at a decimal, 2.5f at a float, and a double at a double.</summary>
    [Fact]
    public async Task A_fractional_outcome_takes_the_type_the_member_gives()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public sealed record Money(decimal Amount, double Rate, float Scale)
            {
                /// <summary>The amount.</summary>
                /// <code>
                /// Money(2.5, 0.5, 1.5) -- Amount --> 2.5
                /// Money(0.1000000000000000000001, 0.5, 1.5) -- Amount --> 0.1000000000000000000001
                /// </code>
                public decimal Amount { get; } = Amount;

                /// <summary>The rate.</summary>
                /// <code>
                /// Money(2.5, 0.1, 1.5) -- Rate --> 0.1
                /// </code>
                public double Rate { get; } = Rate;

                /// <summary>The scale.</summary>
                /// <code>
                /// Money(2.5, 0.5, 0.1) -- Scale --> 0.1
                /// </code>
                public float Scale { get; } = Scale;

                /// <summary>Whole cents, which no fraction is.</summary>
                /// <code>
                /// Money(2.5, 0.5, 1.5) -- Cents() --> 250
                /// Money(2.5, 0.5, 1.5) -- Cents() --> 250.5
                /// </code>
                public int Cents() => (int)(Amount * 100);
            }
            """).Generate();

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                ("Money_Amount_Claims.Line_7", null),
                ("Money_Amount_Claims.Line_8", null),
                ("Money_Cents_Claims.Line_26", null),
                ("Money_Cents_Claims.Line_27", WalkingSkeleton.Printed("PM0501 Money(2.5m, 0.5, 1.5f) -- Cents() --> 250.5 does not hold: it gave 250")),
                ("Money_Rate_Claims.Line_14", null),
                ("Money_Scale_Claims.Line_20", null),
            ],
            outcomes.OrderBy(outcome => outcome.Key, StringComparer.Ordinal).Select(outcome => (outcome.Key, outcome.Value?.Message)));
    }

    [Fact]
    public async Task A_fractional_literal_takes_its_places_type()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public readonly record struct Money(decimal Amount)
            {
                /// <summary>Money from an amount.</summary>
                /// <code>
                /// 2.5 --> Money(2.5)
                /// </code>
                public static implicit operator Money(decimal amount) => new(amount);

                /// <summary>The amount.</summary>
                /// <code>
                /// Money(2.5) --> 2.5
                /// Money(0.1000000000000000000001) --> 0.1000000000000000000001
                /// Money(-2.5) --> -2.5
                /// </code>
                public static explicit operator decimal(Money money) => money.Amount;

                /// <summary>The amount as a float.</summary>
                /// <code>
                /// Money(2.5) --> 2.5
                /// </code>
                public static explicit operator float(Money money) => (float)money.Amount;
            }

            public static class Calc
            {
                /// <summary>Adds a double and a decimal.</summary>
                /// <code>
                /// F(1.5, 2.5) --> 4.0
                /// </code>
                public static double F(double a, decimal b) => a + (double)b;

                /// <summary>Whether the decimal is exactly a tenth and a bit.</summary>
                /// <code>
                /// Tenth(0.1000000000000000000001) --> true
                /// Tenth(0.1) --> false
                /// </code>
                public static bool Tenth(decimal x) => x == 0.1000000000000000000001m;

                /// <summary>Halves a float.</summary>
                /// <code>
                /// Half(2.5) --> 1.25
                /// </code>
                public static float Half(float x) => x / 2;
            }
            """).Generate();

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(9, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Fact]
    public void A_literal_its_place_cant_hold_exactly_stays_PM0524()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Calc
            {
                /// <summary>Takes a decimal.</summary>
                /// <code>
                /// Whole(0.12345678901234567890123456789) --> true
                /// Whole(1e30) --> true
                /// Whole(1.5 + 2.5) --> true
                /// </code>
                public static bool Whole(decimal x) => true;

                /// <summary>Halves a float.</summary>
                /// <code>
                /// Half(0.123456789) --> 0.0
                /// </code>
                public static float Half(float x) => x / 2;
            }
            """).Generate();

        Assert.Equal(
            [
                $"PM0524 /lib/Lib.cs(7,9): '{WalkingSkeleton.Printed("Whole(0.12345678901234567890123456789) --> true")}' does not compile against Calc.Whole(decimal): Argument 1: cannot convert from 'double' to 'decimal'",
                $"PM0524 /lib/Lib.cs(8,9): '{WalkingSkeleton.Printed("Whole(1e30) --> true")}' does not compile against Calc.Whole(decimal): Argument 1: cannot convert from 'double' to 'decimal'",
                $"PM0524 /lib/Lib.cs(9,9): '{WalkingSkeleton.Printed("Whole(1.5 + 2.5) --> true")}' does not compile against Calc.Whole(decimal): Argument 1: cannot convert from 'double' to 'decimal'",
                $"PM0524 /lib/Lib.cs(15,9): '{WalkingSkeleton.Printed("Half(0.123456789) --> 0.0")}' does not compile against Calc.Half(float): Argument 1: cannot convert from 'double' to 'float'",
            ],
            generated.Diagnostics);
    }
}
