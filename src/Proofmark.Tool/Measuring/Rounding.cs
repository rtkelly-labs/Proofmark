using System.Numerics;

namespace Proofmark.Tool.Measuring;

/// <summary>
/// Rounding to a number of decimals on a double's exact value, half to even, as Python's <c>round(x, n)</c> and
/// <c>f"{x:.nf}"</c> round: so a score reads as the complexity report printed it. <see cref="Math.Round(double, int)"/>
/// scales first, which is inexact, so 11.05 (whose double is a little more) can round down on one runtime and up on
/// another.
/// </summary>
internal static class Rounding
{
    /// <summary><paramref name="value"/>, a finite number, rounded to <paramref name="digits"/> decimals.</summary>
    public static double Round(double value, int digits)
    {
        // value = mantissa × 2^exponent exactly; scale by 10^digits and divide out the power of two.
        var bits = BitConverter.DoubleToInt64Bits(Math.Abs(value));
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xFFFFFFFFFFFFFL;
        (mantissa, exponent) = exponent == 0 ? (mantissa, -1074) : (mantissa | (1L << 52), exponent - 1075);
        var numerator = new BigInteger(mantissa) * BigInteger.Pow(10, digits) << Math.Max(exponent, 0);
        var denominator = BigInteger.One << Math.Max(-exponent, 0);

        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
        var twice = remainder * 2;
        if (twice > denominator || (twice == denominator && !quotient.IsEven))
        {
            quotient++;
        }

        return Math.CopySign((double)quotient / Math.Pow(10, digits), value);
    }
}
