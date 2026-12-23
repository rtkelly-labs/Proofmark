using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A type argument only a lambda's result gives, through a definition, an inline lambda or a lambda's parameter, is
/// C#'s to infer, as it is for any expression C# types itself, and a list outcome at a collection class's place
/// says its element type: <c>--&gt; []</c> and <c>--&gt; [0]</c> are typed alike, and neither invents a type.
/// </summary>
public sealed class LambdaResults
{
    private const string Lib = """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Lib;

        public static class Seq
        {
            /// <summary>Take.</summary>
            /// <code>
            /// (twice = x => x * 2)
            /// [1, 2, 3], 2 -- Take(twice) --> [2, 4]
            /// [1, 2, 3], 2 -- Take(twice) --> twice(2) runs
            /// [1, 2, 3], 0 -- Take(twice) --> []    (twice not called)
            /// [1, 2, 3], 0 -- Take(twice) --> [0]    (twice not called)
            /// [1, 2, 3], 2 -- Take(x => x * 2) --> [2, 4]
            /// [1, 2, 3], 0 -- Take(x => x * 2) --> []
            /// </code>
            public static List<TOut> Take<T, TOut>(IEnumerable<T> items, int count, Func<T, TOut> map) => [.. items.Select(map).Take(count)];

            /// <summary>OrderBy.</summary>
            /// <code>
            /// [3, 1, 2] -- OrderBy(x => x) --> [1, 2, 3]
            /// ["bb", "a", "cc", "d"] -- OrderBy(s => size(s)) --> ["a", "d", "bb", "cc"]
            /// (key = x => x)
            /// [3, 1, 2] -- OrderBy(key) --> [1, 2, 3]
            /// </code>
            public static IEnumerable<T> OrderBy<T, TKey>(IEnumerable<T> items, Func<T, TKey> key) => items.OrderBy(key);
        }
        """;

    [Fact]
    public async Task A_lambda_result_is_inferred_alike_whatever_the_outcome_list_holds()
    {
        var generated = DocProject.Of(Lib).Generate();

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            ["Seq_Take_Claims.Line_12", "Seq_Take_Claims.Line_13", "Seq_Take_Claims.Line_14", "Seq_Take_Claims.Line_15", "Seq_Take_Claims.Line_16", "Seq_Take_Claims.Line_17", "Seq_OrderBy_Claims.Line_23", "Seq_OrderBy_Claims.Line_24", "Seq_OrderBy_Claims.Line_26"],
            outcomes.Keys);
        Assert.Equal(
            $"PM0501 {WalkingSkeleton.Printed("[1, 2, 3], 0 -- Take(twice) --> [0]    (twice not called)")} does not hold: it gave []",
            outcomes["Seq_Take_Claims.Line_15"]!.Message);
        Assert.All(outcomes.Where(outcome => outcome.Key != "Seq_Take_Claims.Line_15").Select(outcome => outcome.Value), Assert.Null);
    }
}
