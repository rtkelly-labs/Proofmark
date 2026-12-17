using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Claims never say async. A plain input at a place that takes a task of a value is given as a completed one
/// (<c>Task.FromResult</c>, <c>ValueTask.FromResult</c>); a lambda or definition for a delegate that returns a task of
/// a value is written async, awaiting a completed task so C# never warns that it awaits nothing; and a stand-in there
/// returns a completed default.
/// </summary>
public sealed class AsyncClaims
{
    private const string Lib = """
        using System;
        using System.Threading.Tasks;

        namespace Lib;

        public static class Later
        {
            /// <summary>Doubles a number that is coming.</summary>
            /// <code>
            /// 3 -- Twice() --> 6
            /// </code>
            public static async Task<int> Twice(this Task<int> n) => await n * 2;

            /// <summary>Halves a number that is coming.</summary>
            /// <code>
            /// 4 -- Half() --> 2
            /// </code>
            public static async ValueTask<int> Half(ValueTask<int> n) => await n / 2;

            /// <summary>Applies f, except to 0.</summary>
            /// <code>
            /// (inc = x => x + 1)
            /// 2 -- ApplyAsync(x => x + 1) --> 3
            /// 0 -- ApplyAsync(x => x) --> 0    (f not called)
            /// 2 -- ApplyAsync(inc) --> 3
            /// 2 -- ApplyAsync(f) --> 0
            /// 2 -- ApplyAsync(f) --> f(2) runs
            /// </code>
            public static async Task<int> ApplyAsync(int n, Func<int, Task<int>> f) => n == 0 ? 0 : await f(n);

            /// <summary>Applies f to a number.</summary>
            /// <code>
            /// 2 -- Soon(x => x * 5) --> 10
            /// </code>
            public static async ValueTask<int> Soon(int n, Func<int, ValueTask<int>> f) => await f(n);
        }
        """;

    [Fact]
    public async Task A_task_place_takes_a_completed_task_and_a_task_delegate_an_async_lambda()
    {
        var generated = DocProject.Of(Lib).Generate();

        Assert.Empty(generated.Diagnostics);
        Assert.Empty(generated.Warnings);
        var sources = string.Concat(generated.Sources.Values);
        Assert.Contains("global::Lib.Later.Twice(global::System.Threading.Tasks.Task.FromResult(3))", sources, StringComparison.Ordinal);
        Assert.Contains("global::Lib.Later.Half(global::System.Threading.Tasks.ValueTask.FromResult(4))", sources, StringComparison.Ordinal);
        Assert.Contains(
            "global::Lib.Later.ApplyAsync(2, async x => { await global::System.Threading.Tasks.Task.CompletedTask; return (x + 1); })",
            sources,
            StringComparison.Ordinal);
        Assert.Contains(
            "global::Lib.Later.ApplyAsync(2, async (__a0) => { __calls.Record(\"f\", new object[] { __a0 }); await global::System.Threading.Tasks.Task.CompletedTask; return default; })",
            sources,
            StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(8, outcomes.Count);
        Assert.All(outcomes, outcome => Assert.Null(outcome.Value));
    }
}
