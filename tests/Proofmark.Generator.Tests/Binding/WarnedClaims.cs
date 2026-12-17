using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A claim whose C# compiles with a warning the binder maps (a member marked obsolete) is reported once, as PM0528 at the claim, and that warning alone is disabled around the claim's
/// body: under TreatWarningsAsErrors no CSxxxx reaches the user from it. Any other warning is C#'s own and still reaches
/// the user, mapped to the claim's line. Claims are emitted with nullable annotations off, so a null in a nullable
/// project (<c>null -- Count() --> 0</c>) gives no warning at all.
/// </summary>
public sealed class WarnedClaims
{
    private const string Lib = """
        #nullable enable
        using System;

        namespace Lib;

        public static class Calc
        {
            /// <summary>Adds.</summary>
            /// <code>
            /// 2, 3 -- Add() --> Add(1, 4)
            /// </code>
            [Obsolete("use Sum")]
            public static int Add(int a, int b) => a + b;

            /// <summary>Counts.</summary>
            /// <code>
            /// null -- Count() --> 0
            /// "ab" -- Count() --> 2
            /// </code>
            public static int Count(string text) => text is null ? 0 : text.Length;

            /// <summary>Halves.</summary>
            /// <code>
            /// 4 -- Half() --> 2
            /// </code>
            [Obsolete]
            public static int Half(int x) => x / 2;

            /// <summary>Holds.</summary>
            /// <code>
            /// 1 -- Holds(x => x < x) --> false
            /// </code>
            public static bool Holds(int x, Func<int, bool> test) => test(x);
        }
        """;

    [Fact]
    public async Task A_mapped_warning_is_PM0528_once_at_the_claim_and_any_other_is_CSharps_own()
    {
        var generated = DocProject.Of(Lib).GenerateNullable();

        Assert.Equal(
            [
                $"PM0528 {DocProject.LibPath}(10,9): '{WalkingSkeleton.Printed("2, 3 -- Add() --> Add(1, 4)")}' compiles with C#'s warning CS0618: 'Calc.Add(int, int)' is obsolete: 'use Sum'",
                $"PM0528 {DocProject.LibPath}(24,9): '{WalkingSkeleton.Printed("4 -- Half() --> 2")}' compiles with C#'s warning CS0612: 'Calc.Half(int)' is obsolete",
            ],
            generated.Diagnostics);
        Assert.Equal([$"CS1718 {DocProject.LibPath}(31): Comparison made to same variable; did you mean to compare something else?"], generated.Warnings);
        var sources = string.Concat(generated.Sources.Values);
        Assert.Equal(1, Count(sources, "#pragma warning disable CS0618\n"));
        Assert.Equal(1, Count(sources, "#pragma warning restore CS0618\n"));
        Assert.Equal(1, Count(sources, "#pragma warning disable CS0612\n"));
        Assert.Equal(4, Count(sources, "#pragma warning"));
        var outcomes = await generated.RunTests();
        Assert.All(outcomes.Values, Assert.Null);
        Assert.Equal(5, outcomes.Count);
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, "", StringComparison.Ordinal).Length) / part.Length;
}
