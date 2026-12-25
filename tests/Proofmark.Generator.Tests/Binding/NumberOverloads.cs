using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Overloads that differ only in the size of a number: a claim runs the one it documents, whichever types C# has a
/// literal for, and a call to another member picks the overload its number would, worked out or written.
/// </summary>
public sealed class NumberOverloads
{
    private static readonly string[] Types = ["sbyte", "byte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal", "short?", "ulong?"];

    [Fact]
    public async Task A_literal_runs_the_documented_overload_of_every_number_type()
    {
        var members = Types.Select(type => $"""
                /// <summary>Of.</summary>
                /// <code>
                /// 7 -- Of() --> "{type}"
                /// Of(3 + 4) --> "{type}"
                /// </code>
                public static string Of({type} number) => "{type}";
            """);
        var generated = DocProject.Of($"namespace Lib;\n\npublic static class Numbers\n{{\n{string.Join("\n\n", members)}\n}}\n").Generate();

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(2 * Types.Length, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Theory]
    [InlineData("sbyte", "-129")]
    [InlineData("sbyte", "128")]
    [InlineData("byte", "-1")]
    [InlineData("byte", "256")]
    [InlineData("short", "-32769")]
    [InlineData("short", "32768")]
    [InlineData("ushort", "-1")]
    [InlineData("ushort", "65536")]
    [InlineData("uint", "-1")]
    [InlineData("uint", "4294967296")]
    [InlineData("ulong", "-1")]
    [InlineData("bool", "7")]
    [InlineData("int[]", "7")]
    [InlineData("short", "7.5")]
    public void A_literal_the_type_does_not_hold_is_not_cast_to_it(string type, string number)
    {
        var generated = DocProject.Of($$"""
            namespace Lib;

            public static class Numbers
            {
                /// <summary>Of.</summary>
                /// <code>{{number}} -- Of() --> "{{type}}"</code>
                public static string Of({{type}} number) => "{{type}}";

                public static string Of(string text) => text;
            }
            """).Generate();

        Assert.StartsWith("PM0524 ", Assert.Single(generated.Diagnostics), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_number_worked_out_calls_the_overload_the_number_written_does()
    {
        var generated = DocProject.Of("""
            using System.Collections.Generic;

            namespace Lib;

            public static class Texts
            {
                /// <summary>Same.</summary>
                /// <code>
                /// Kind(7) -- Same() --> "int"
                /// Kind(3 + 4) -- Same() --> "int"
                /// Kind([3 + 4, 1]) -- Same() --> "ints"
                /// Kind(2147483647 + 1) -- Same() --> "long"
                /// Kind([2147483647 + 1, 1]) -- Same() --> "longs"
                /// Kind(Big()) -- Same() --> "long"
                /// Kind(Big() + 1) -- Same() --> "long"
                /// </code>
                public static string Same(string text) => text;

                /// <summary>Named.</summary>
                /// <code>
                /// 7 -- Named() --> "Int32"
                /// 3 + 4 -- Named() --> "Int32"
                /// </code>
                public static string Named<T>(T item) => typeof(T).Name;
            }
            """).Generate("""
            using System.Collections.Generic;

            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tests.Kinds))]

            namespace Tests
            {
                public static class Kinds
                {
                    public static string Kind(int number) => "int";

                    public static string Kind(long number) => "long";

                    public static string Kind(IEnumerable<int> numbers) => "ints";

                    public static string Kind(IEnumerable<long> numbers) => "longs";

                    public static long Big() => 7;
                }
            }
            """);

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(9, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }
}
