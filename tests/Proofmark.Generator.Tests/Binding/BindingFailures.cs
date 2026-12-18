using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Each way a doc claim fails to bind is one PM052x at the claim's line, with the whole message, and no generated code:
/// an ambiguous registration (PM0521), a form not run as a test yet (PM0522), a member the project does not reference
/// (PM0523) and a stand-in (PM0525). PM0520 and PM0524 are in <see cref="WalkingSkeleton"/>.
/// </summary>
public sealed class BindingFailures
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
    public void A_name_two_registered_classes_define_is_PM0521()
    {
        const string registered = """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tags.A), typeof(Tags.B))]

            namespace Tags
            {
                public static class A { public static int Twice(int x) => x * 2; }

                public static class B { public static int Twice(int x) => x + x; }
            }
            """;

        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ Twice(2) + 1")).Generate(registered);

        Assert.Equal(
            [$"PM0521 {DocProject.LibPath}(7,27): 'Twice' is registered by A and B; write Tags.A.Twice or Tags.B.Twice, or register only one of them"],
            generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public void Two_registered_classes_of_the_global_namespace_are_named_bare()
    {
        const string registered = """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(A), typeof(B))]

            public static class A { public static int Twice(int x) => x * 2; }

            public static class B { public static int Twice(int x) => x + x; }
            """;

        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ Twice(2) + 1")).Generate(registered);

        Assert.Equal(
            [$"PM0521 {DocProject.LibPath}(7,27): 'Twice' is registered by A and B; write A.Twice or B.Twice, or register only one of them"],
            generated.Diagnostics);
    }

    [Fact]
    public void A_form_not_run_as_a_test_yet_is_PM0522()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ {}")).Generate();

        Assert.Equal(
            [$"PM0522 {DocProject.LibPath}(7,27): an empty map {{}} has no type to write in C#; give it an entry"],
            generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    /// <summary>A Given sets up a stand-in or a fake; run without it, the claim would test something else.</summary>
    [Fact]
    public void A_claim_with_a_Given_is_PM0522_and_never_run_without_it()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ 5    given f() == 1")).Generate();

        Assert.Equal(
            [$"PM0522 {DocProject.LibPath}(7,9): 'given f() == 1' sets up a stand-in or a fake, which is not run as a test yet"],
            generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public void A_member_the_project_does_not_reference_is_PM0523()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ 5")).Generate(referenced: false);

        Assert.Equal(
            [$"PM0523 {DocProject.LibPath}(9,5): Lib.Calc.Add(int, int) is not in the assemblies this project references; reference the project it is documented in"],
            generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public void A_claim_that_does_not_parse_is_its_parser_code_at_its_line()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ 5 +")).Generate();

        Assert.Equal([$"PM0103 {DocProject.LibPath}(7,30): expected a value after '+', but the expression ended"], generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public void A_claim_CEL_refuses_is_the_Checkers_code_at_its_operator()
    {
        var generated = DocProject.Of(Calc("2, 3 -- Add() --> 5 + 0.5")).Generate();

        Assert.Equal([$"PM0202 {DocProject.LibPath}(7,29): '+' can't add an int and a double; convert one with int() or double()"], generated.Diagnostics);
        Assert.Equal(("A doc claim's CEL is ill-typed", Microsoft.CodeAnalysis.DiagnosticSeverity.Error), (generated.Run.Diagnostics[0].Descriptor.Title.ToString(System.Globalization.CultureInfo.InvariantCulture), generated.Run.Diagnostics[0].Severity));
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public void A_note_on_a_stand_in_nothing_records_is_PM0525()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ 5    (log not called)")).Generate();

        Assert.Equal(
            [$"PM0525 {DocProject.LibPath}(7,9): '(log not called)' checks a stand-in the claim passes no lambda or name for, which is not run as a test yet"],
            generated.Diagnostics);
    }

    [Fact]
    public void A_claim_that_a_stand_in_nothing_records_runs_is_PM0525()
    {
        var generated = DocProject.Of(Calc("2, 3 ── Add() ──▶ log(5) runs")).Generate();

        Assert.Equal(
            [$"PM0525 {DocProject.LibPath}(7,9): 'log(5) runs' checks a stand-in the claim passes no lambda or name for, which is not run as a test yet"],
            generated.Diagnostics);
    }

    [Fact]
    public void A_stand_in_is_PM0525()
    {
        var generated = DocProject.Of(Calc("f(2), 3 ── Add() ──▶ 5")).Generate();

        Assert.Equal(
            [$"PM0525 {DocProject.LibPath}(7,9): 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)"],
            generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }
}
