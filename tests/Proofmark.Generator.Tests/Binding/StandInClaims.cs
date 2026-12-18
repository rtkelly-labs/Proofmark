using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A claim checks a stand-in at a delegate parameter of the documented member. A lambda the claim passes there, or a
/// definition, records its calls when a note or a 'runs' outcome names it (by the parameter's name or its own); a name
/// the claim never defines becomes a delegate that records its calls and returns a default, when nothing infers a type
/// from what it returns. <c>(f not called)</c> fails as PM0502 when it ran; <c>f(1) runs</c> as PM0501 when no call had
/// those arguments. A check on a name nothing records could never fail, so it stays PM0525.
/// </summary>
public sealed class StandInClaims
{
    private const string Lib = """
        using System;
        using System.Threading.Tasks;

        namespace Lib;

        public static class Flow
        {
            /// <summary>Applies f, except to 0.</summary>
            /// <code>
            /// (inc = x => x + 1)
            /// 0 -- Apply(x => x + 1) --> 0    (f not called)
            /// 2 -- Apply(x => x * 10) --> 20    (f not called)
            /// 0 -- Apply(inc) --> 0    (inc not called)
            /// 3 -- Apply(inc) --> 4    (f not called)
            /// 1 -- Apply(x => x) --> 1    (g not called)
            /// </code>
            public static int Apply(int n, Func<int, int> f) => n == 0 ? 0 : f(n);

            /// <summary>Logs a negative number.</summary>
            /// <code>
            /// 1 -- Tee(log) --> 1    (log not called)
            /// -1 -- Tee(log) --> -1
            /// -1 -- Tee(log) --> log(0 - 1) runs
            /// 1 -- Tee(log) --> log(1) runs
            /// -1 -- Tee(log) --> log runs
            /// </code>
            public static int Tee(int n, Action<int> log)
            {
                if (n < 0)
                {
                    log(n);
                }

                return n;
            }

            /// <summary>Runs the step on a positive number.</summary>
            /// <code>
            /// 1 -- RunAsync(step) --> step(1) runs
            /// 0 -- RunAsync(step) --> 0    (step not called)
            /// 2 -- RunAsync(step) --> 2    (step not called)
            /// </code>
            public static async Task<int> RunAsync(int n, Func<int, Task> step)
            {
                if (n > 0)
                {
                    await step(n);
                }

                return n;
            }

            /// <summary>Folds the pair.</summary>
            /// <code>
            /// 0, 0 -- Fold((a, b) => 1) --> 0    (f not called)
            /// </code>
            public static int Fold(int a, int b, Func<int, int, int> f) => a + b == 0 ? 0 : f(a, b);

            /// <summary>Makes a number, except for 0.</summary>
            /// <code>
            /// (bad = () => Nope)
            /// 1 -- Lazy(make) --> 0    (make not called)
            /// 1 -- Lazy(() => 5) --> 0    (make not called)
            /// 0 -- Lazy(make) --> make() runs
            /// 0 -- Lazy(bad) --> 0    (bad not called)
            /// 0 -- Lazy(make) --> make(Nope) runs
            /// 0 -- Lazy(make) --> make(x: 1) runs
            /// 0 -- Lazy(make) --> make(1) runs
            /// 0 -- Lazy(make) --> make.Invoke() runs
            /// </code>
            public static int Lazy(int n, Func<int> make) => n == 0 ? make() : 0;

            /// <summary>Visits each number.</summary>
            /// <code>
            /// [1, 2] -- Visit(x => Noop(x)) --> 2    (visit not called)
            /// [] -- Visit(x => Noop(x)) --> 0    (visit not called)
            /// </code>
            public static int Visit(int[] items, Action<int> visit)
            {
                foreach (var item in items)
                {
                    visit(item);
                }

                return items.Length;
            }

            /// <summary>Maps; a stand-in's result fixes the type, so the claim must define it.</summary>
            /// <code>
            /// 1 -- Map(f) --> 1    (f not called)
            /// </code>
            public static U Map<T, U>(T x, Func<T, U> f) => f(x);
        }

        public sealed class Counter
        {
            private readonly int start;

            public Counter(int start) => this.start = start;

            /// <summary>Steps on from a positive start.</summary>
            /// <code>
            /// Counter(0) -- Step(x => x + 1) --> 0    (f not called)
            /// Counter(2) -- Step(f: x => x + 1) --> 3    (f not called)
            /// </code>
            public int Step(Func<int, int> f) => start > 0 ? f(start) : start;
        }
        """;

    private const string Registered = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tags))]

        public static class Tags
        {
            public static Lib.Counter Counter(int start) => new(start);

            public static void Noop(int x)
            {
            }
        }
        """;

    [Fact]
    public async Task A_checked_stand_in_records_its_calls_and_fails_when_the_claim_is_wrong()
    {
        var generated = DocProject.Of(Lib).Generate(Registered);

        Assert.Equal(
            [
                $"PM0525 {DocProject.LibPath}(15,9): '(g not called)' checks a stand-in the claim passes no lambda or name for, which is not run as a test yet",
                $"PM0525 {DocProject.LibPath}(25,9): 'log runs' is not a stand-in called with its arguments in order, such as f(1) runs",
                $"PM0520 {DocProject.LibPath}(61,22): 'Nope' is not a definition, a lambda parameter, Flow.Lazy(int, Func<int>) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                $"PM0533 {DocProject.LibPath}(65,9): '{WalkingSkeleton.Printed("0 -- Lazy(bad) --> 0    (bad not called)")}' uses bad, whose definition at line 61 is refused, so the claim is not run; fix the definition",
                $"PM0520 {DocProject.LibPath}(66,34): 'Nope' is not a definition, a lambda parameter, Flow.Lazy(int, Func<int>) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                $"PM0525 {DocProject.LibPath}(67,9): 'make(x: 1) runs' is not a stand-in called with its arguments in order, such as f(1) runs",
                $"PM0525 {DocProject.LibPath}(69,9): 'make.Invoke() runs' is not a stand-in called with its arguments in order, such as f(1) runs",
                $"PM0525 {DocProject.LibPath}(90,18): 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)",
            ],
            generated.Diagnostics);
        var sources = string.Concat(generated.Sources.Values);
        Assert.Contains(
            $$"""
                            var __calls = new global::Proofmark.Testing.CallLog();
            #line 11 "/lib/Lib.cs"
                            await global::Proofmark.Testing.ClaimCheck.Of(() => global::Lib.Flow.Apply(0, x => { __calls.Record("f", new object[] { x }); return (x + 1); })).Gives("{{WalkingSkeleton.Printed("0 -- Apply(x => x + 1) --> 0    (f not called)")}}", () => 0);
            #line 11 "/lib/Lib.cs"
                            global::Proofmark.Testing.Verdict.NotCalled(__calls, "f");
            """.Replace("\r\n", "\n", StringComparison.Ordinal),
            sources,
            StringComparison.Ordinal);
        Assert.Contains(
            $$"""await global::Proofmark.Testing.ClaimCheck.Runs("{{WalkingSkeleton.Printed("1 -- RunAsync(step) --> step(1) runs")}}", __calls, "step", new object[] { ((int)(1)) }, () => global::Lib.Flow.RunAsync(1, async (__a0) => { __calls.Record("step", new object[] { __a0 }); await global::System.Threading.Tasks.Task.CompletedTask; }));""",
            sources,
            StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                ("Counter_Step_Claims.Line_103", null),
                ("Counter_Step_Claims.Line_104", "PM0502 f was called once, with (2); the claim says it was not called"),
                ("Flow_Apply_Claims.Line_11", null),
                ("Flow_Apply_Claims.Line_12", "PM0502 f was called once, with (2); the claim says it was not called"),
                ("Flow_Apply_Claims.Line_13", null),
                ("Flow_Apply_Claims.Line_14", "PM0502 inc was called once, with (3); the claim says it was not called"),
                ("Flow_Fold_Claims.Line_55", null),
                ("Flow_Lazy_Claims.Line_62", null),
                ("Flow_Lazy_Claims.Line_63", null),
                ("Flow_Lazy_Claims.Line_64", null),
                ("Flow_Lazy_Claims.Line_68", $"PM0501 {WalkingSkeleton.Printed("0 -- Lazy(make) --> make(1) runs")} does not hold: make was called once, with ()"),
                ("Flow_RunAsync_Claims.Line_39", null),
                ("Flow_RunAsync_Claims.Line_40", null),
                ("Flow_RunAsync_Claims.Line_41", "PM0502 step was called once, with (2); the claim says it was not called"),
                ("Flow_Tee_Claims.Line_21", null),
                ("Flow_Tee_Claims.Line_22", null),
                ("Flow_Tee_Claims.Line_23", null),
                ("Flow_Tee_Claims.Line_24", $"PM0501 {WalkingSkeleton.Printed("1 -- Tee(log) --> log(1) runs")} does not hold: log was not called"),
                ("Flow_Visit_Claims.Line_75", "PM0502 visit was called twice, with (1) and (2); the claim says it was not called"),
                ("Flow_Visit_Claims.Line_76", null),
            ],
            outcomes.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => (o.Key, o.Value?.Message)));
    }
}
