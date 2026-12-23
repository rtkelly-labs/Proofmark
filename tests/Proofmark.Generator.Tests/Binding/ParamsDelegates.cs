using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Each argument in a params array of delegates stands at the array's element: a lambda for a delegate that returns a
/// task is written async, as claims never say async, and a note checks a stand-in there by the parameter's name or its own.
/// </summary>
public sealed class ParamsDelegates
{
    private const string Lib = """
        using System;
        using System.Threading.Tasks;

        namespace Lib;

        public static class Steps
        {
            /// <summary>Runs each step on the value, stopping at 0.</summary>
            /// <code>
            /// (twice = x => x * 2)
            /// 2 -- ThenAsync(x => x * 10, x => x + 1) --> 21
            /// 2 -- ThenAsync(twice, x => x + 1) --> 5
            /// 0 -- ThenAsync(x => x + 1, twice) --> 0    (steps not called)
            /// 2 -- ThenAsync(x => x - 2, more) --> 0    (more not called)
            /// 2 -- ThenAsync(x => x - 1, more) --> 0
            /// 2 -- ThenAsync([x => x + 1]) --> 3
            /// </code>
            public static async Task<int> ThenAsync(int start, params Func<int, Task<int>>[] steps)
            {
                var value = start;
                foreach (var step in steps)
                {
                    if (value == 0)
                    {
                        break;
                    }

                    value = await step(value);
                }

                return value;
            }

            /// <summary>Runs each step, as ThenAsync does.</summary>
            /// <code>
            /// (late = async x => x)
            /// (odd = x => nope(x))
            /// 2 -- Then(x => x + 1, late) --> 3
            /// 2 -- Then(x => x + 1, odd) --> 3    (odd not called)
            /// </code>
            public static int Then(int start, params Func<int, int>[] steps)
            {
                var value = start;
                foreach (var step in steps)
                {
                    value = step(value);
                }

                return value;
            }

            /// <summary>Nothing.</summary>
            /// <code>
            /// Zero(1) --> 0
            /// </code>
            public static int Zero() => 0;

            /// <summary>Applies the step.</summary>
            /// <code>
            /// Apply(x => x + 1, 1) --> 2
            /// </code>
            public static int Apply(Func<int, int> step, int value) => step(value);
        }
        """;

    [Fact]
    public async Task Each_delegate_in_a_params_array_is_written_for_its_element()
    {
        var generated = DocProject.Of(Lib).Generate();
        Assert.Equal(
            [
                "PM0407 /lib/Lib.cs(16,25): a lambda can only be an argument to a call or the value of a definition",
                "PM0511 /lib/Lib.cs(36,17): Proofmark has no async: tasks are awaited for you; write x => x",
                "PM0525 /lib/Lib.cs(37,21): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                $"PM0533 /lib/Lib.cs(38,9): '{WalkingSkeleton.Printed("2 -- Then(x => x + 1, late) --> 3")}' uses late, whose definition at line 36 is refused, so the claim is not run; fix the definition",
                $"PM0533 /lib/Lib.cs(39,9): '{WalkingSkeleton.Printed("2 -- Then(x => x + 1, odd) --> 3    (odd not called)")}' uses odd, whose definition at line 37 is refused, so the claim is not run; fix the definition",
                $"PM0524 /lib/Lib.cs(54,9): '{WalkingSkeleton.Printed("Zero(1) --> 0")}' does not compile against Steps.Zero(): No overload for method 'Zero' takes 1 arguments",
            ],
            generated.Diagnostics);
        var source = string.Concat(generated.Sources.Values);
        Assert.Contains("global::Lib.Steps.ThenAsync(2, async x => { await global::System.Threading.Tasks.Task.CompletedTask; return (x * 10); }, async x =>", source, StringComparison.Ordinal);
        Assert.Contains("async (__a0) => { __calls.Record(\"more\"", source, StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            ["Steps_ThenAsync_Claims.Line_11", "Steps_ThenAsync_Claims.Line_12", "Steps_ThenAsync_Claims.Line_13", "Steps_ThenAsync_Claims.Line_14", "Steps_ThenAsync_Claims.Line_15", "Steps_Apply_Claims.Line_60"],
            outcomes.Keys);
        Assert.All(outcomes.Values, Assert.Null);
    }
}
