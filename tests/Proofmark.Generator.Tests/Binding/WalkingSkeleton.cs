using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Doc claims end to end, in process: one claim in a library's doc comment is bound, emitted, compiled and run; an
/// altered claim fails with PM0501 at its doc line; a claim that can't bind is a PMxxxx at its line, and the compiler
/// sees no generated code that fails. The packed two-project run (eng/build.cs, target Skeleton) proves the same as a
/// user installs it.
/// </summary>
public sealed class WalkingSkeleton
{
    private static string Calc(string claim) => $$"""
        namespace Lib;

        public static class Calc
        {
            /// <summary>Adds.</summary>
            /// <code>
            /// {{claim}}
            /// </code>
            public static int Add(int a, int b) => a + b;
        }
        """;

    [Fact]
    public async Task A_valid_claim_is_bound_emitted_compiled_and_passes()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ 5")).Generate();

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(["Calc_Add_Claims.Line_7"], outcomes.Keys);
        Assert.Null(outcomes["Calc_Add_Claims.Line_7"]);
    }

    [Fact]
    public async Task A_member_in_the_global_namespace_is_bound()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ 5").Replace("namespace Lib;", "// The global namespace.", StringComparison.Ordinal)).Generate();

        Assert.Empty(generated.Diagnostics);
        Assert.Null((await generated.RunTests())["Calc_Add_Claims.Line_7"]);
    }

    [Fact]
    public async Task An_altered_claim_fails_with_PM0501_at_its_doc_line()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ 6")).Generate();

        var failure = Assert.IsType<ClaimFailedException>((await generated.RunTests())["Calc_Add_Claims.Line_7"]);
        Assert.Equal("PM0501", failure.Code);
        Assert.Equal($"PM0501 {Printed("2, 3 ── Add() ──▶ 6")} does not hold: it gave 5", failure.Message);
        Assert.Contains($"{DocProject.LibPath}:line 7", failure.StackTrace, StringComparison.Ordinal);
    }

    /// <summary>
    /// A claim on a conversion operator converts its operand, as the operator documents; a claim with inputs that never
    /// applies it runs another member, which is PM0531, and a claim on an ordinary member has its type fixed by the call
    /// alone, so an unconverted value does
    /// not hold.
    /// </summary>
    [Fact]
    public async Task A_claim_on_a_conversion_operator_converts_its_operand()
    {
        const string Meters = """
            namespace Lib;

            public readonly record struct Meters(int Value)
            {
                /// <summary>Whole meters.</summary>
                /// <code>
                /// 3 ──▶ M(3)
                /// 3 ── CompareTo(3) ──▶ 0
                /// </code>
                public static implicit operator Meters(int value) => new(value);

                /// <summary>The same meters.</summary>
                /// <code>
                /// 3 ──▶ M(3)
                /// </code>
                public Meters Same() => this;
            }

            public static class Units
            {
                public static Meters M(int value) => new(value);
            }
            """;
        var generated = DocProject.Of(Meters).Generate("[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Units))]");

        Assert.Equal(
            [
                $"PM0531 {DocProject.LibPath}(8,9): '{Printed("3 ── CompareTo(3) ──▶ 0")}' runs int.CompareTo(int), not Meters.implicit operator Meters(int): a claim on an operator runs it; write it as the operator applied to operands of the types it takes",
                $"PM0531 {DocProject.LibPath}(14,9): '{Printed("3 ──▶ M(3)")}' never calls Meters.Same(): a claim exercises its documented member; write it as a call of Same",
            ],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Null(outcomes["Meters_op_Implicit_Claims.Line_7"]);
        Assert.False(outcomes.ContainsKey("Meters_op_Implicit_Claims.Line_8"));
        Assert.False(outcomes.ContainsKey("Meters_Same_Claims.Line_14"));
    }

    [Fact]
    public async Task A_value_CSharp_cannot_give_the_calls_type_is_compared_as_any_value()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ [5]")).Generate();

        Assert.Empty(generated.Diagnostics);
        Assert.Contains("ClaimCheck.GivesEqual(", generated.Sources.Values.Single(), StringComparison.Ordinal);
        var failure = Assert.IsType<ClaimFailedException>((await generated.RunTests())["Calc_Add_Claims.Line_7"]);
        Assert.Equal($"PM0501 {Printed("2, 3 ── Add() ──▶ [5]")} does not hold: it gave 5", failure.Message);
    }

    [Fact]
    public void An_unbindable_claim_is_a_PM_diagnostic_at_its_line_and_no_compiler_error()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ Sum(5)")).Generate();

        Assert.Equal(
            [$"PM0520 {DocProject.LibPath}(7,27): 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]"],
            generated.Diagnostics);
        Assert.Empty(generated.Errors);
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public void PM0520_names_the_classes_of_the_member_s_assembly_that_define_the_name()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ Sum(5)") + """

            public static class Sums { public static int Sum(int x) => x; }
            public static class Totals { public static int Sum = 5; }
            public static class Outer { public static class Inner { public static int Sum => 5; } }
            public static class Open<T> { public static int Sum(int x) => x; }
            internal static class Hidden { public static int Sum(int x) => x; }
            public class Instance { public int Sum(int x) => x; }
            public static class Private { private static int Sum(int x) => x; }
            public delegate int Sum(int x);
            """).Generate();

        Assert.Equal(
            [$"PM0520 {DocProject.LibPath}(7,27): 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; Lib.Outer.Inner, Lib.Sums and Lib.Totals define it: register the one it means with [assembly: ProofmarkFunctions(typeof(...))]"],
            generated.Diagnostics);
    }

    [Fact]
    public void PM0520_names_the_one_class_that_defines_the_name_on_every_line_and_never_a_registered_one()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ Five\n    /// 1, 4 ── Add() ──▶ Five") + """

            public static class Fives { public static int Five => 5; }
            public static class Tags { public static int Five(int x) => x; }
            """).Generate("[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tags))]");

        Assert.Equal(
            [
                $"PM0520 {DocProject.LibPath}(7,27): 'Five' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; Lib.Fives defines it: register it with [assembly: ProofmarkFunctions(typeof(Lib.Fives))]",
                $"PM0520 {DocProject.LibPath}(8,27): 'Five' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; Lib.Fives defines it: register it with [assembly: ProofmarkFunctions(typeof(Lib.Fives))]",
            ],
            generated.Diagnostics);
    }

    [Fact]
    public async Task An_enum_PM0520_names_binds_once_it_is_registered()
    {
        var project = DocProject.Of("""
            namespace Lib;

            public enum Light { Red, Green }

            public static class Lights
            {
                /// <summary>The light after.</summary>
                /// <code>
                /// Red -- Next() --> Green
                /// </code>
                public static Light Next(Light light) => light == Light.Red ? Light.Green : Light.Red;
            }
            """);

        Assert.Equal(
            [$"PM0520 {DocProject.LibPath}(9,9): 'Red' is not a definition, a lambda parameter, Lights.Next(Light) or a registered function; Lib.Light defines it: register it with [assembly: ProofmarkFunctions(typeof(Lib.Light))]"],
            project.Generate().Diagnostics);
        var registered = project.Generate("[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Light))]");
        Assert.Empty(registered.Diagnostics);
        Assert.Null(Assert.Single(await registered.RunTests()).Value);
    }

    [Fact]
    public void A_claim_that_does_not_compile_is_PM0524_at_its_line()
    {
        var generated = DocProject.Of(Calc("2, \"three\" ── Add() ──▶ 5")).Generate();

        Assert.Equal(
            [$"PM0524 {DocProject.LibPath}(7,9): '{Printed("2, \"three\" ── Add() ──▶ 5")}' does not compile against Calc.Add(int, int): Argument 2: cannot convert from 'string' to 'int'"],
            generated.Diagnostics);
        Assert.Empty(generated.Errors);
    }

    /// <summary>A claim line as the printer writes it, so these tests follow the canonical notation.</summary>
    internal static string Printed(string line) =>
        Scenarios.ClaimPrinter.TryPrintLine((Scenarios.Claim)Scenarios.ClaimParser.ParseLine(line, new(1, 1)).Line!, out var printed) ? printed : line;
}
