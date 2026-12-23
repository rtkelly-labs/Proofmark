using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A named step, a definition that holds an unapplied call (Decision Log 2026-12-18), is applied by naming it as a
/// claim's operation: the input takes the call's first place, or the place one '_' marks. A failing claim says which
/// call the step is; a step that can't be applied is PM0522, and one step used as two overloads is PM0521.
/// </summary>
public sealed class NamedSteps
{
    [Fact]
    public async Task A_step_takes_its_input_at_its_first_place_or_its_hole_and_a_failure_names_the_call()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Calc
            {
                /// <summary>Add.</summary>
                /// <code>
                /// (add3 = Add(3))
                /// 4 -- add3 --> 7
                /// 4 -- add3 --> 8
                /// </code>
                public static int Add(int x, int y) => x + y;

                /// <summary>Sub.</summary>
                /// <code>
                /// (from10 = Sub(10, _))
                /// 15 -- from10 --> -5
                /// 15 -- from10 --> 5
                /// </code>
                public static int Sub(int x, int y) => x - y;
            }
            """).Generate();

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                ("Calc_Add_Claims.Line_8", null),
                ("Calc_Add_Claims.Line_9", "PM0501 4 -- add3 --> 8 (add3 is Add(3)) does not hold: it gave 7"),
                ("Calc_Sub_Claims.Line_16", null),
                ("Calc_Sub_Claims.Line_17", "PM0501 15 -- from10 --> 5 (from10 is Sub(10, _)) does not hold: it gave -5"),
            ],
            outcomes.OrderBy(outcome => outcome.Key, StringComparer.Ordinal).Select(outcome => (outcome.Key, outcome.Value?.Message)));
    }

    [Fact]
    public void A_step_that_cant_be_applied_is_refused_where_it_is_written()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Calc
            {
                /// <summary>Sub.</summary>
                /// <code>
                /// (from10 = Sub(10, _))
                /// (both = Sub(_, _))
                /// (deep = Sub(System.Math.Abs(_), 1))
                /// (listed = [_, 1])
                /// (mapped = {1: _})
                /// 1, 2 -- from10 --> 0
                /// x: 1 -- from10 --> 0
                /// from10 --> 0
                /// 5 -- both --> 0
                /// 10, 4 -- Sub() --> 6
                /// </code>
                public static int Sub(int x, int y) => x - y;

                /// <summary>Add.</summary>
                /// <code>
                /// (from10 = Sub(10, _))
                /// 1 -- from10 --> -9
                /// 1, 2 -- Add() --> 3
                /// </code>
                public static int Add(int x, int y) => x + y;
            }
            """).Generate();

        Assert.Equal(
            [
                "PM0522 /lib/Lib.cs(8,17): a step takes one input, so it has one '_'; make another step for the other",
                "PM0522 /lib/Lib.cs(9,17): '_' marks where a step's input goes only as an argument of the step's own call, such as Between(10, _)",
                "PM0522 /lib/Lib.cs(10,19): '_' marks where a step's input goes only as an argument of the step's own call, such as Between(10, _)",
                "PM0522 /lib/Lib.cs(11,19): '_' marks where a step's input goes only as an argument of the step's own call, such as Between(10, _)",
                "PM0522 /lib/Lib.cs(12,9): 'from10' takes one input, at its '_'; give it one, such as x -- from10",
                "PM0522 /lib/Lib.cs(13,9): 'from10' takes one input, at its '_'; give it one, such as x -- from10",
                "PM0522 /lib/Lib.cs(14,9): 'from10' is a step, which takes its input from the claim: give it one, such as x -- from10",
                "PM0522 /lib/Lib.cs(15,9): 'both' is a step whose definition is refused, so the claim is not run; fix the definition",
                "PM0522 /lib/Lib.cs(23,9): 'from10' puts its input at '_' in Sub, which is not the member the block documents; a step's '_' is an argument of that member",
            ],
            generated.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [Fact]
    public async Task A_claims_files_step_fits_an_overload_as_its_call_and_calls_one_overload()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Calc
            {
                public static int Pad(int x, int y) => x * 100 + y;
                public static int Pad(int x, int y, int z) => x * 100 + y * 10 + z;
            }
            """).GenerateClaims("Lib.Calc.Pad\n    (pad1 = Pad(1))\n    (pad12 = Pad(1, 2))\n    (front = Pad(_, 2))\n    4 -- pad1 --> 401\n    4 -- pad12 --> 412\n    4 -- front --> 402\n    4, 5 -- pad1 --> 0\n    (seven = 7)\n    4 -- seven --> 0\n");

        Assert.Equal(
            [
                "PM0521 /tests/claims/lib.claims(8,5): '4, 5 -- pad1 --> 0' uses the step pad1 as Calc.Pad(int, int, int), where an earlier claim uses it as Calc.Pad(int, int); a step calls one member, so make a step for each",
                "PM0531 /tests/claims/lib.claims(10,5): '4 -- seven --> 0' calls none of the members 'Lib.Calc.Pad' names, which take 2 or 3 arguments: Calc.Pad(int, int), Calc.Pad(int, int, int); give it the arguments one of them takes",
            ],
            generated.Diagnostics.Select(diagnostic => diagnostic.ToString()));
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [("Calc_Pad_Claims.Line_5", null), ("Calc_Pad_Claims.Line_7", null), ("Calc_Pad_Claims2.Line_6", null)],
            outcomes.OrderBy(outcome => outcome.Key, StringComparer.Ordinal).Select(outcome => (outcome.Key, outcome.Value?.Message)));
    }
}
