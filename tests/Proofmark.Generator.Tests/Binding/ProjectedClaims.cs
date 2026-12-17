using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A <c>[ProofmarkProjection]</c> method in a registered class is how claims compare and describe its type: the
/// generator registers it when the test assembly loads, so a value holding an array compares by its items, and a
/// failure writes the items. A projection method of any other shape is PM0526.
/// </summary>
public sealed class ProjectedClaims
{
    private const string Lib = """
        namespace Lib;

        public readonly struct Errors
        {
            public Errors(string[] items) => Items = items;

            public string[] Items { get; }
        }

        public static class Shop
        {
            /// <summary>Fails.</summary>
            /// <code>
            /// "sold out" ── Refuse() ──▶ Fail("sold out")
            /// "sold out" ── Refuse() ──▶ Fail("declined")
            /// </code>
            public static Errors Refuse(string reason) => new([reason]);
        }

        public static class Library
        {
            [Proofmark.Testing.ProofmarkProjection]
            public static object Bad(Errors one, Errors two) => one;
        }
        """;

    private const string Tags = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tests.Tags))]

        namespace Tests
        {
            public static class Tags
            {
                public static Lib.Errors Fail(string reason) => new([reason]);

                [Proofmark.Testing.ProofmarkProjection]
                public static object CompareAs(Lib.Errors errors) => errors.Items;
            }
        }
        """;

    [Fact]
    public async Task A_registered_projection_compares_and_describes_its_type()
    {
        var generated = DocProject.Of(Lib).Generate(Tags);

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Null(outcomes["Shop_Refuse_Claims.Line_14"]);
        Assert.Equal($"PM0501 {WalkingSkeleton.Printed("\"sold out\" ── Refuse() ──▶ Fail(\"declined\")")} does not hold: it gave [\"sold out\"]", outcomes["Shop_Refuse_Claims.Line_15"]!.Message);
    }

    [Fact]
    public void A_projection_of_another_shape_is_PM0526()
    {
        const string bad = """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tests.Tags), typeof(Lib.Library), typeof(Tests.Other))]

            namespace Tests
            {
                public static class Tags
                {
                    [Proofmark.Testing.ProofmarkProjection] public static object Generic<T>(T value) => value;
                    [Proofmark.Testing.ProofmarkProjection] public static void Nothing(Lib.Errors errors) { }
                    [Proofmark.Testing.ProofmarkProjection] public static object ByRef(ref Lib.Errors errors) => errors;
                    [Proofmark.Testing.ProofmarkProjection] public static object Span(System.Span<int> items) => items.Length;
                    [Proofmark.Testing.ProofmarkProjection] internal static object Hidden(Lib.Errors errors) => errors;
                    public static object Unmarked(Lib.Errors errors) => errors;
                }

                public sealed class Other
                {
                    [Proofmark.Testing.ProofmarkProjection] public object Instance(Lib.Errors errors) => errors;
                }
            }
            """;

        var generated = DocProject.Of(Lib).Generate(bad);

        const string shape = "can't be a projection: a projection is a public static method that takes one value of a closed type and returns what claims compare it as";
        Assert.Equal(
            [
                $"PM0526 /tests/Test0.cs(7,70): Tags.Generic {shape}",
                $"PM0526 /tests/Test0.cs(8,68): Tags.Nothing {shape}",
                $"PM0526 /tests/Test0.cs(9,70): Tags.ByRef {shape}",
                $"PM0526 /tests/Test0.cs(10,70): Tags.Span {shape}",
                $"PM0526 /tests/Test0.cs(11,72): Tags.Hidden {shape}",
                $"PM0526 /tests/Test0.cs(1,12): Library.Bad {shape}",
                $"PM0526 /tests/Test0.cs(17,63): Other.Instance {shape}",
            ],
            generated.Diagnostics.Where(diagnostic => diagnostic.StartsWith("PM0526", StringComparison.Ordinal)));
    }
}
