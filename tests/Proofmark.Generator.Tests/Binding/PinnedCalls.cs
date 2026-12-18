using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A claim runs the member it documents, never another overload of its name: an argument of an overloaded member is
/// written as its place's type (a list C#'s array doesn't convert to as a collection expression), a value that doesn't
/// convert implicitly is left to C#, whose error names it, and a conversion claim applies the documented operator. A
/// call C# still binds to another overload, whatever types it writes, is PM0531.
/// </summary>
public sealed class PinnedCalls
{
    private const string Lib = """
        using System.Collections.Generic;

        namespace Lib;

        public readonly record struct Money(long Cents)
        {
            /// <summary>From cents.</summary>
            /// <code>
            /// 250 --> Money(250)
            /// Nope --> Money(1)
            /// Money(3) --> Money(3)
            /// </code>
            public static implicit operator Money(long cents) => new(cents);
        }

        public static class Sums
        {
            /// <summary>Size.</summary>
            /// <code>
            /// [1, 2] -- Size() --> 2
            /// </code>
            public static int Size(List<int> items) => items.Count;

            public static int Size(string text) => -1;

            /// <summary>Whole.</summary>
            /// <code>
            /// 2 -- Whole() --> 2
            /// 1.5 -- Whole() --> 1
            /// 2 -- Whole() --> Whole(Nope)
            /// </code>
            public static int Whole(int value) => value;

            public static int Whole(string text) => -1;
        }

        public static class Errors
        {
            /// <summary>Count.</summary>
            /// <code>
            /// Count("a", "b") --> 2
            /// </code>
            public static int Count<TError>(params TError[] errors) => errors.Length;

            public static int Count<T>(params string[] errors) => -1;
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
    public async Task A_claim_calls_the_overload_it_documents_and_a_conversion_claim_its_operator()
    {
        var generated = DocProject.Of(Lib).Generate(Tags);

        Assert.Equal(
            [
                $"PM0520 {DocProject.LibPath}(10,9): 'Nope' is not a definition, a lambda parameter, Money.implicit operator Money(long) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                $"PM0520 {DocProject.LibPath}(30,32): 'Nope' is not a definition, a lambda parameter, Sums.Whole(int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                $"PM0531 {DocProject.LibPath}(11,9): '{WalkingSkeleton.Printed("Money(3) --> Money(3)")}' applies no conversion, not Money.implicit operator Money(long): its value is already what the operator gives; give a value of the type the operator takes",
                $"PM0524 {DocProject.LibPath}(29,9): '{WalkingSkeleton.Printed("1.5 -- Whole() --> 1")}' does not compile against Sums.Whole(int): Argument 1: cannot convert from 'double' to 'int'",
                $"PM0531 {DocProject.LibPath}(41,9): '{WalkingSkeleton.Printed("Count(\"a\", \"b\") --> 2")}' calls Errors.Count<T>(params string[]), not Errors.Count<TError>(params TError[]): C# picks that overload for these arguments whatever types the call writes; give arguments only Errors.Count<TError>(params TError[]) takes",
            ],
            generated.Diagnostics);
        var sources = string.Concat(generated.Sources.Values);
        Assert.Contains("() => ((global::Lib.Money)(250))", sources, StringComparison.Ordinal);
        Assert.Contains("global::Lib.Sums.Size(((global::System.Collections.Generic.List<int>)([.. new[] { 1, 2 }])))", sources, StringComparison.Ordinal);
        Assert.Contains("global::Lib.Sums.Whole(((int)(2)))", sources, StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(["Money_op_Implicit_Claims.Line_9", "Sums_Size_Claims.Line_20", "Sums_Whole_Claims.Line_28"], outcomes.Keys);
        Assert.All(outcomes.Values, Assert.Null);
    }
}
