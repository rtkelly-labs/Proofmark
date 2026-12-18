using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// An input computed at a place of a .NET number type is written in that type, as the host would write it: arithmetic
/// and a choice at one number, a list and a map or filter at an array or a sequence of them. An overflow is the host's:
/// a constant one doesn't compile, one at run time throws.
/// </summary>
public sealed class PlacedInputs
{
    [Fact]
    public async Task Arithmetic_in_an_input_is_written_in_its_places_type()
    {
        var generated = DocProject.Of("""
            using System.Collections.Generic;
            using System.Linq;

            namespace Lib;

            public static class Calc
            {
                /// <summary>Adds ints.</summary>
                /// <code>
                /// 7 - 2 * 3 / 1 % 4, 0 -- Add() --> 5
                /// -(2), 3 -- Add() --> 1
                /// true ? 1 + 1 : 3, 3 -- Add() --> 5
                /// size("ab"), 3 -- Add() --> 5
                /// 2147483647 + 1 - 1, 0 -- Add() --> 2147483647
                /// nope + 1, 3 -- Add() --> 5
                /// true ? 1 + nope : 2, 3 -- Add() --> 5
                /// nope ? 1 : 2, 3 -- Add() --> 5
                /// true ? nope : 2, 3 -- Add() --> 5
                /// true ? 1 : nope, 3 -- Add() --> 5
                /// </code>
                public static int Add(int a, int b) => a + b;

                /// <summary>A long.</summary>
                /// <code>
                /// 2147483647 + 1 -- Long() --> 2147483648
                /// </code>
                public static long Long(long x) => x;

                /// <summary>A ulong.</summary>
                /// <code>
                /// 1 + 1 -- ULong() --> 2
                /// </code>
                public static ulong ULong(ulong x) => x;

                /// <summary>A uint.</summary>
                /// <code>
                /// 1 + 1 -- UInt() --> 2
                /// </code>
                public static uint UInt(uint x) => x;

                /// <summary>Exact sums.</summary>
                /// <code>
                /// 0.1 + 0.2 -- Decimal() --> 0.3
                /// 2147483647 + 1 -- Decimal() --> 2147483648
                /// </code>
                public static decimal Decimal(decimal x) => x;

                /// <summary>A float.</summary>
                /// <code>
                /// 0.5 + 1.5 -- Float() --> 2.0
                /// 1 + 1 -- Float() --> 2
                /// </code>
                public static float Float(float x) => x;

                /// <summary>A double.</summary>
                /// <code>
                /// 0.5 + 1.5 -- Double() --> 2.0
                /// 1 + 1 -- Double() --> 2
                /// </code>
                public static double Double(double x) => x;

                /// <summary>A short, which C# adds as an int.</summary>
                /// <code>
                /// 30000 + 1 -- Short() --> 30001
                /// </code>
                public static short Short(short x) => x;

                /// <summary>An sbyte.</summary>
                /// <code>
                /// 1 + 1 -- SByte() --> 2
                /// </code>
                public static sbyte SByte(sbyte x) => x;

                /// <summary>A byte.</summary>
                /// <code>
                /// 1 + 1 -- Byte() --> 2
                /// </code>
                public static byte Byte(byte x) => x;

                /// <summary>A ushort.</summary>
                /// <code>
                /// 1 + 1 -- UShort() --> 2
                /// </code>
                public static ushort UShort(ushort x) => x;

                /// <summary>Two, of any type.</summary>
                /// <code>
                /// 1 + 1 -- Same() --> 2
                /// </code>
                public static T Same<T>(T x) => x;

                /// <summary>An optional int.</summary>
                /// <code>
                /// 1 -- Maybe() --> 1
                /// </code>
                public static int? Maybe(int? x) => x;
            }
            """).Generate();

        // A constant overflow is C#'s compile error; a choice or arithmetic over a stand-in still names it.
        Assert.Equal(
            [
                "PM0525 /lib/Lib.cs(15,9): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                "PM0525 /lib/Lib.cs(16,20): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                "PM0525 /lib/Lib.cs(17,9): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                "PM0525 /lib/Lib.cs(18,16): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                "PM0525 /lib/Lib.cs(19,20): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                $"PM0524 /lib/Lib.cs(14,9): '{WalkingSkeleton.Printed("2147483647 + 1 - 1, 0 -- Add() --> 2147483647")}' does not compile against Calc.Add(int, int): The operation overflows at compile time in checked mode",
            ],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                ("Calc_Add_Claims.Line_10", null),
                ("Calc_Add_Claims.Line_11", null),
                ("Calc_Add_Claims.Line_12", null),
                ("Calc_Add_Claims.Line_13", null),
                ("Calc_Byte_Claims.Line_76", null),
                ("Calc_Decimal_Claims.Line_43", null),
                ("Calc_Decimal_Claims.Line_44", null),
                ("Calc_Double_Claims.Line_57", null),
                ("Calc_Double_Claims.Line_58", null),
                ("Calc_Float_Claims.Line_50", null),
                ("Calc_Float_Claims.Line_51", null),
                ("Calc_Long_Claims.Line_25", null),
                ("Calc_Maybe_Claims.Line_94", null),
                ("Calc_SByte_Claims.Line_70", null),
                ("Calc_Same_Claims.Line_88", null),
                ("Calc_Short_Claims.Line_64", null),
                ("Calc_UInt_Claims.Line_37", null),
                ("Calc_ULong_Claims.Line_31", null),
                ("Calc_UShort_Claims.Line_82", null),
            ],
            outcomes.OrderBy(outcome => outcome.Key, StringComparer.Ordinal).Select(outcome => (outcome.Key, outcome.Value?.Message)));
    }

    [Fact]
    public async Task A_list_map_or_filter_in_an_input_is_an_array_of_its_places_numbers()
    {
        var generated = DocProject.Of("""
            using System.Collections.Generic;
            using System.Linq;

            namespace Lib;

            public static class Calc
            {
                /// <summary>Counts.</summary>
                /// <code>
                /// [1, 2].map(x, x * 10) -- Count() --> 2
                /// [1, 2, 3].filter(x, x > 1) -- Count() --> 2
                /// [1, 2, 3].map(x, x > 1, x * 10) -- Count() --> 2
                /// ["a", "bb"].map(s, size(s)) -- Count() --> 2
                /// [] -- Count() --> 0
                /// [1, 2].map(x, x + 2147483647) -- Count() --> 2
                /// [1, nope] -- Count() --> 2
                /// [1].map(x, nope) -- Count() --> 1
                /// nope.map(x, x) -- Count() --> 1
                /// [1].filter(x, nope) -- Count() --> 1
                /// </code>
                public static int Count(int[] xs) => xs.Length;

                /// <summary>Sums a list.</summary>
                /// <code>
                /// [1, 2] -- List() --> 3
                /// </code>
                public static long List(IReadOnlyList<long> xs) => xs.Sum();

                /// <summary>Sums a sequence.</summary>
                /// <code>
                /// [1, 2] -- Sequence() --> 3
                /// </code>
                public static long Sequence(IEnumerable<long> xs) => xs.Sum();

                /// <summary>Sums a collection.</summary>
                /// <code>
                /// [1, 2] -- Collection() --> 3
                /// </code>
                public static long Collection(IReadOnlyCollection<long> xs) => xs.Sum();

                /// <summary>Sums an IList.</summary>
                /// <code>
                /// [1, 2] -- Listed() --> 3
                /// </code>
                public static long Listed(IList<long> xs) => xs.Sum();

                /// <summary>Sums an ICollection.</summary>
                /// <code>
                /// [1, 2] -- Collected() --> 3
                /// </code>
                public static long Collected(ICollection<long> xs) => xs.Sum();

                /// <summary>Sums decimals.</summary>
                /// <code>
                /// [1.5, 2] -- Money() --> 3.5
                /// </code>
                public static decimal Money(decimal[] xs) => xs.Sum();

                /// <summary>Sums strings' sizes.</summary>
                /// <code>
                /// ["a", "bb"] -- Sizes() --> 3
                /// </code>
                public static int Sizes(string[] xs) => xs.Sum(x => x.Length);
            }
            """).Generate();

        Assert.Equal(
            [
                "PM0525 /lib/Lib.cs(16,13): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                "PM0525 /lib/Lib.cs(17,20): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                "PM0525 /lib/Lib.cs(18,9): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                "PM0525 /lib/Lib.cs(19,23): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
            ],
            generated.Diagnostics);
        // An overflow at run time is the host's, thrown as C# throws it.
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                ("Calc_Collected_Claims.Line_49", null),
                ("Calc_Collection_Claims.Line_37", null),
                ("Calc_Count_Claims.Line_10", null),
                ("Calc_Count_Claims.Line_11", null),
                ("Calc_Count_Claims.Line_12", null),
                ("Calc_Count_Claims.Line_13", null),
                ("Calc_Count_Claims.Line_14", null),
                ("Calc_Count_Claims.Line_15", WalkingSkeleton.Printed("PM0501 [1, 2].map(x, x + 2147483647) -- Count() --> 2 does not hold: it threw OverflowException: Arithmetic operation resulted in an overflow.")),
                ("Calc_List_Claims.Line_25", null),
                ("Calc_Listed_Claims.Line_43", null),
                ("Calc_Money_Claims.Line_55", null),
                ("Calc_Sequence_Claims.Line_31", null),
                ("Calc_Sizes_Claims.Line_61", null),
            ],
            outcomes.OrderBy(outcome => outcome.Key, StringComparer.Ordinal).Select(outcome => (outcome.Key, outcome.Value?.Message)));
    }

    /// <summary>
    /// An instance member's own arguments are numbered as a static one's are, and division happens in the place's type:
    /// 7 / 2 is 3.5 at a double or a decimal, as the host divides those, and 3 at an int.
    /// </summary>
    [Fact]
    public async Task An_instance_members_arguments_and_division_are_in_the_places_type()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public sealed record Box(int Value)
            {
                /// <summary>Plus.</summary>
                /// <code>
                /// Box(1) -- Plus(1 + 1) --> 3
                /// </code>
                public int Plus(int x) => Value + x;

                /// <summary>Many.</summary>
                /// <code>
                /// Box(1) -- Many([1, 2].map(x, x * 10)) --> 31
                /// </code>
                public int Many(int[] xs) => Value + System.Linq.Enumerable.Sum(xs);
            }

            public static class Calc
            {
                /// <summary>A double.</summary>
                /// <code>
                /// 7 / 2 -- Double() --> 3.5
                /// 7 % 2 -- Double() --> 1
                /// </code>
                public static double Double(double x) => x;

                /// <summary>A decimal.</summary>
                /// <code>
                /// 7 / 2 -- Decimal() --> 3.5
                /// </code>
                public static decimal Decimal(decimal x) => x;

                /// <summary>An int.</summary>
                /// <code>
                /// 7 / 2 -- Int() --> 3
                /// </code>
                public static int Int(int x) => x;
            }
            """).Generate();

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                ("Box_Many_Claims.Line_13", null),
                ("Box_Plus_Claims.Line_7", null),
                ("Calc_Decimal_Claims.Line_29", null),
                ("Calc_Double_Claims.Line_22", null),
                ("Calc_Double_Claims.Line_23", null),
                ("Calc_Int_Claims.Line_35", null),
            ],
            outcomes.OrderBy(outcome => outcome.Key, StringComparer.Ordinal).Select(outcome => (outcome.Key, outcome.Value?.Message)));
    }
}
