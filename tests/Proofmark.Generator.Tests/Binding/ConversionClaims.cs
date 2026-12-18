using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A conversion claim applies the operator it documents: an implicit one converts its operand, an explicit one casts
/// it, and a number outcome is written as the operator's result, so <c>Money(375) --&gt; 3.75</c> compares decimals.
/// Explicit operators from one type are told apart by what they give.
/// </summary>
public sealed class ConversionClaims
{
    private const string Lib = """
        namespace Lib;

        public readonly record struct Money(long Cents)
        {
            /// <summary>From cents.</summary>
            /// <code>
            /// 250 --> Money(250)
            /// </code>
            public static implicit operator Money(long cents) => new(cents);

            /// <summary>As decimal.</summary>
            /// <code>
            /// Money(375) --> 3.75
            /// Money(375) --> 3.7
            /// Money(400) --> 4
            /// </code>
            public static explicit operator decimal(Money m) => m.Cents / 100m;

            /// <summary>As double.</summary>
            /// <code>
            /// Money(375) --> 3.75
            /// </code>
            public static explicit operator double(Money m) => m.Cents / 100d;

            /// <summary>As int.</summary>
            /// <code>
            /// Money(400) --> 4
            /// Money(500) --> 5u
            /// </code>
            public static explicit operator int(Money m) => (int)(m.Cents / 100);

            /// <summary>As text.</summary>
            /// <code>
            /// Money(5) --> "5c"
            /// Money(7) --> 7
            /// </code>
            public static explicit operator string(Money m) => $"{m.Cents}c";
        }
        """;

    private const string Tags = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tests.Tags))]

        namespace Tests
        {
            public static class Tags
            {
                public static Lib.Money Money(long cents) => new(cents);
            }
        }
        """;

    [Fact]
    public async Task A_conversion_claim_applies_its_operator_and_compares_as_its_result()
    {
        var generated = DocProject.Of(Lib).Generate(Tags);
        Assert.Empty(generated.Diagnostics);
        Assert.Contains("() => ((decimal)(global::Tests.Tags.Money(375))), () => ((decimal)(3.75))", string.Concat(generated.Sources.Values), StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            ["Money_op_Implicit_Claims.Line_7", "Money_op_Explicit_Claims.Line_13", "Money_op_Explicit_Claims.Line_14", "Money_op_Explicit_Claims.Line_15", "Money_op_Explicit_Claims2.Line_21", "Money_op_Explicit_Claims3.Line_27", "Money_op_Explicit_Claims3.Line_28", "Money_op_Explicit_Claims4.Line_34", "Money_op_Explicit_Claims4.Line_35"],
            outcomes.Keys);
        Assert.Equal($"PM0501 {WalkingSkeleton.Printed("Money(375) --> 3.7")} does not hold: it gave 3.75", outcomes["Money_op_Explicit_Claims.Line_14"]!.Message);
        Assert.Equal($"PM0501 {WalkingSkeleton.Printed("Money(7) --> 7")} does not hold: it gave \"7c\"", outcomes["Money_op_Explicit_Claims4.Line_35"]!.Message);
        Assert.All(outcomes.Where(outcome => outcome.Key is not ("Money_op_Explicit_Claims.Line_14" or "Money_op_Explicit_Claims4.Line_35")).Select(outcome => outcome.Value), Assert.Null);
    }
}
