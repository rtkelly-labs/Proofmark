using System.Globalization;

namespace Money;

/// <summary>An amount of one currency, held in minor units (pence, cents) so arithmetic never rounds.</summary>
public readonly record struct Money(long Minor, string Currency)
{
    /// <summary>Pounds and pence.</summary>
    /// <code>
    /// 3, 75 -- Gbp() --> Pence(375)
    /// 0, 5 -- Gbp() --> Pence(5)
    /// </code>
    public static Money Gbp(long pounds, long pence = 0) => new((pounds * 100) + pence, "GBP");

    /// <summary>Pence, as a sterling amount.</summary>
    public static Money Pence(long pence) => new(pence, "GBP");

    /// <summary>Dollars and cents.</summary>
    public static Money Usd(long dollars, long cents = 0) => new((dollars * 100) + cents, "USD");

    /// <summary>Adds two amounts of one currency; adding two currencies is refused, never converted.</summary>
    /// <code>
    /// Gbp(1, 50) + Gbp(2, 25) --> Gbp(3, 75)
    /// </code>
    /// <code lang="pending">
    /// Gbp(1, 50), Gbp(2, 25) -- op_Addition() --> Gbp(3, 75)
    /// Gbp(1), Usd(1) -- op_Addition() --> throws InvalidOperationException
    /// </code>
    public static Money operator +(Money a, Money b) => a.Currency == b.Currency
        ? new(a.Minor + b.Minor, a.Currency)
        : throw new InvalidOperationException($"can't add {a.Currency} to {b.Currency}");

    /// <summary>Multiplies an amount by a whole number.</summary>
    /// <code lang="pending">
    /// Gbp(1, 25), 3 -- op_Multiply() --> Gbp(3, 75)
    /// </code>
    public static Money operator *(Money a, int times) => a with { Minor = a.Minor * times };

    /// <summary>Compares two amounts of one currency.</summary>
    /// <code lang="pending">
    /// Gbp(1), Gbp(2) -- op_LessThan() --> true
    /// Gbp(2), Gbp(1) -- op_LessThan() --> false
    /// </code>
    public static bool operator <(Money a, Money b) => a.Minor < b.Minor;

    /// <summary>Compares two amounts of one currency.</summary>
    public static bool operator >(Money a, Money b) => a.Minor > b.Minor;

    /// <summary>A whole number of pence is a sterling amount.</summary>
    /// <code>
    /// 250 --> Pence(250)
    /// </code>
    public static implicit operator Money(int pence) => Pence(pence);

    /// <summary>The amount in major units, for display; the currency is dropped.</summary>
    /// <code>
    /// Gbp(3, 75) --> 3.75
    /// </code>
    public static explicit operator double(Money money) => money.Minor / 100.0;

    /// <summary>The total of amounts of one currency, added with +; an empty total has no currency, so it is refused.</summary>
    /// <code>
    /// [Gbp(1, 50), Gbp(2, 25)] -- Sum() --> Gbp(3, 75)
    /// [Gbp(1, 50), Gbp(2, 25)] -- Sum() --> Gbp(1, 50) + Gbp(2, 25)
    /// [Pence(5)] -- Sum() --> Pence(5)
    /// [Gbp(1), Usd(1)] -- Sum() --> throws InvalidOperationException    two currencies never add
    /// [] -- Sum() --> throws InvalidOperationException
    /// </code>
    public static Money Sum(params Money[] amounts) => amounts.Length > 0
        ? amounts.Aggregate(static (a, b) => a + b)
        : throw new InvalidOperationException("an empty total has no currency");

    /// <summary>Splits an amount into parts that differ by at most one minor unit and add back to the whole.</summary>
    /// <code>
    /// Gbp(10) -- Split(3) --> [Pence(334), Pence(333), Pence(333)]
    /// Gbp(1) -- Split(4) --> [Pence(25), Pence(25), Pence(25), Pence(25)]
    /// Pence(2) -- Split(3) --> [Pence(1), Pence(1), Pence(0)]
    /// Gbp(1) -- Split(0) --> throws ArgumentOutOfRangeException
    /// </code>
    public Money[] Split(int parts)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parts);
        var (each, left) = (Minor / parts, Minor % parts);
        var currency = Currency;
        return [.. Enumerable.Range(0, parts).Select(i => new Money(each + (i < left ? 1 : 0), currency))];
    }

    /// <summary>The amount as its currency code and major units, the same in every culture.</summary>
    /// <code>
    /// Gbp(3, 75) -- ToString() --> "GBP 3.75"
    /// Usd(1200) -- ToString() --> "USD 1200.00"
    /// </code>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Currency} {Minor / 100m:0.00}");
}
