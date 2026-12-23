using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Claims on one member, so in one generated class, that the compile check treats differently: one compiles as
/// written, one only once its bare input is cast to its place's type, one names a bare input in an open place (PM0527),
/// and one uses an obsolete member (PM0528). Each claim moves through its own candidates; the others are not disturbed.
/// </summary>
public sealed class MixedRetries
{
    private const string Lib = """
        using System.Collections.Generic;
        using System.Linq;

        namespace Lib;

        public readonly record struct Meters(int Value)
        {
            public static implicit operator Meters(int value) => new(value);

            /// <summary>The value and the number of items.</summary>
            /// <code>
            /// M(1) -- Pick([5]) --> 2
            /// Zero -- Pick([5]) --> 1
            /// M(1), [] -- Pick() --> 1
            /// M(1) -- Pick([Old(5)]) --> 2
            /// </code>
            public int Pick<T>(IEnumerable<T> items) => Value + items.Count();
        }
        """;

    private const string Tags = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tests.Tags))]

        namespace Tests
        {
            public static class Tags
            {
                public static int Zero => 0;

                public static Lib.Meters M(int value) => new(value);

                [System.Obsolete("use New")]
                public static int Old(int value) => value;
            }
        }
        """;

    [Fact]
    public async Task Each_claim_moves_through_its_own_candidates()
    {
        var generated = DocProject.Of(Lib).Generate(Tags);

        Assert.Equal(
            [
                $"PM0527 {DocProject.LibPath}(14,9): '{WalkingSkeleton.Printed("M(1), [] -- Pick() --> 1")}' never says what T is, nor does [], so Meters.Pick<T>(IEnumerable<T>) has nothing to take it from; give an input, a lambda's result or the outcome a value of that type",
                $"PM0528 {DocProject.LibPath}(15,9): '{WalkingSkeleton.Printed("M(1) -- Pick([Old(5)]) --> 2")}' compiles with C#'s warning CS0618: 'Tags.Old(int)' is obsolete: 'use New'",
            ],
            generated.Diagnostics);
        var sources = string.Concat(generated.Sources.Values);
        Assert.Contains("global::Tests.Tags.M(1).Pick<int>(new[] { 5 })", sources, StringComparison.Ordinal);
        Assert.Contains("((global::Lib.Meters)(global::Tests.Tags.Zero)).Pick<int>(new[] { 5 })", sources, StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [("Meters_Pick_Claims.Line_12", null), ("Meters_Pick_Claims.Line_13", null), ("Meters_Pick_Claims.Line_15", null)],
            outcomes.Select(o => (o.Key, o.Value?.Message)).Order());
    }
}
