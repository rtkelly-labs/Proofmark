using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A bare input (a tag such as <c>Zero</c>, or <c>[]</c>) has no type of its own, so C# can't infer from it. When the
/// claim doesn't compile as written, the input is given the closed type of its place in the documented member; when
/// that type has a type argument the claim never fixes, the claim is PM0527; a claim C# refuses for another reason keeps
/// C#'s own PM0524. A place of a type no list converts to is C#'s
/// own error.
/// </summary>
public sealed class BareInputs
{
    private const string Lib = """
        using System.Collections.Generic;
        using System.Linq;

        namespace Lib;

        public readonly record struct Meters(int Value)
        {
            public static implicit operator Meters(int value) => new(value);

            /// <summary>The value.</summary>
            /// <code>
            /// Zero ── Whole ──▶ 0
            /// </code>
            public int Whole => Value;
        }

        public static class Sums
        {
            /// <summary>Total.</summary>
            /// <code>
            /// [] ── Total() ──▶ 0
            /// </code>
            public static int Total(IEnumerable<int> items) => items.Sum();

            /// <summary>Size.</summary>
            /// <code>
            /// [] ── Size() ──▶ 0
            /// </code>
            public static int Size(int[] items) => items.Length;

            /// <summary>First.</summary>
            /// <code>
            /// [] ── First() ──▶ throws InvalidOperationException
            /// </code>
            public static int First(IList<int> items) => items.First();

            /// <summary>Name.</summary>
            /// <code>
            /// [] ── Name() ──▶ "x"
            /// </code>
            public static string Name(object value) => "x";

            /// <summary>Any.</summary>
            /// <code>
            /// [] ── Any() ──▶ false
            /// </code>
            public static bool Any<T>(IEnumerable<T> items) => items.Any();

            /// <summary>Kept: a place of a type with no type arguments at all.</summary>
            /// <code>
            /// 1 ── Kept() ──▶ 1
            /// </code>
            public static int Kept(dynamic value) => 1;

            /// <summary>Twice.</summary>
            /// <code>
            /// Zero ── Twice() ──▶ Zero.Nope
            /// </code>
            public static int Twice(Meters meters) => meters.Value * 2;
        }

        public sealed class Bag : List<int>
        {
            /// <summary>Total.</summary>
            /// <code>
            /// [] ── Total ──▶ 0
            /// </code>
            public int Total => Count;
        }
        """;

    private const string Tags = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tests.Tags))]

        namespace Tests
        {
            public static class Tags
            {
                public static int Zero => 0;
            }
        }
        """;

    [Fact]
    public async Task A_bare_input_takes_its_places_closed_type_or_is_PM0527()
    {
        var generated = DocProject.Of(Lib).Generate(Tags);

        Assert.Equal(
            [
                $"PM0524 {DocProject.LibPath}(39,9): '{WalkingSkeleton.Printed("[] ── Name() ──▶ \"x\"")}' does not compile against Sums.Name(object): Cannot initialize type 'object' with a collection expression because the type is not constructible.",
                $"PM0527 {DocProject.LibPath}(45,9): '{WalkingSkeleton.Printed("[] ── Any() ──▶ false")}' never says what type [] is, so Sums.Any<T>(IEnumerable<T>) has nothing to take its type arguments from; give the input a value of the type it means, such as [1] or Some(1)",
                $"PM0524 {DocProject.LibPath}(57,9): '{WalkingSkeleton.Printed("Zero ── Twice() ──▶ Zero.Nope")}' does not compile against Sums.Twice(Meters): 'int' does not contain a definition for 'Nope' and no accessible extension method 'Nope' accepting a first argument of type 'int' could be found (are you missing a using directive or an assembly reference?)",
            ],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(["Meters_Whole_Claims.Line_12", "Sums_Total_Claims.Line_21", "Sums_Size_Claims.Line_27", "Sums_First_Claims.Line_33", "Sums_Kept_Claims.Line_51", "Bag_Total_Claims.Line_66"], outcomes.Keys);
        Assert.All(outcomes.Values, Assert.Null);
        var sources = string.Concat(generated.Sources.Values);
        Assert.Contains("((global::Lib.Meters)(global::Tests.Tags.Zero)).Whole", sources, StringComparison.Ordinal);
        Assert.Contains("((global::Lib.Bag)([])).Total", sources, StringComparison.Ordinal);
    }
}
