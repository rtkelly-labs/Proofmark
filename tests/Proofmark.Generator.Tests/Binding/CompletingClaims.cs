using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A bare <c>runs</c> outcome claims only that the call completes: whatever it gives, a void call's too, and a task
/// it returns awaited. A throw fails with what it threw; a block's definition named runs is its value.
/// </summary>
public sealed class CompletingClaims
{
    [Fact]
    public async Task A_call_that_completes_runs_and_one_that_throws_fails_with_what_it_threw()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Text
            {
                /// <summary>Splits.</summary>
                /// <code>
                /// "1" -- Split() --> runs
                /// "x" -- Split() --> runs
                /// </code>
                public static System.Collections.Generic.List<int> Split(this string text) => [.. System.Linq.Enumerable.Select(text.Split(','), int.Parse)];

                /// <summary>Visits each item.</summary>
                /// <code>
                /// [1] -- Each(x => x) --> runs
                /// </code>
                public static void Each(this System.Collections.Generic.IEnumerable<int> items, System.Func<int, int> f)
                {
                    foreach (var item in items)
                    {
                        _ = f(item);
                    }
                }

                /// <summary>Waits.</summary>
                /// <code>
                /// Later(true) --> runs
                /// Later(false) --> runs
                /// </code>
                public static async System.Threading.Tasks.Task Later(bool fine)
                {
                    await System.Threading.Tasks.Task.Yield();
                    if (!fine)
                    {
                        throw new System.InvalidOperationException("not fine");
                    }
                }

                /// <summary>Gives three; here runs is a definition.</summary>
                /// <code>
                /// (runs = 3)
                /// Three() --> runs
                /// </code>
                public static int Three() => 3;
            }
            """).Generate();

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                ("Text_Each_Claims.Line_14", (string?)null),
                ("Text_Later_Claims.Line_26", null),
                ("Text_Later_Claims.Line_27", $"PM0501 {WalkingSkeleton.Printed("Later(false) --> runs")} does not hold: it threw InvalidOperationException: not fine"),
                ("Text_Split_Claims.Line_7", null),
                ("Text_Split_Claims.Line_8", $"PM0501 {WalkingSkeleton.Printed("\"x\" -- Split() --> runs")} does not hold: it threw FormatException: The input string 'x' was not in a correct format."),
                ("Text_Three_Claims.Line_41", null),
            ],
            outcomes.OrderBy(outcome => outcome.Key, StringComparer.Ordinal).Select(outcome => (outcome.Key, outcome.Value?.Message)));
    }

    [Fact]
    public void A_runs_claim_whose_call_is_refused_says_why()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Text
            {
                /// <summary>Gives three.</summary>
                /// <code>
                /// Three(nope) --> runs
                /// </code>
                public static int Three(int x) => 3;
            }
            """).Generate();

        Assert.Equal(
            ["PM0525 /lib/Lib.cs(7,15): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)"],
            generated.Diagnostics);
    }
}
