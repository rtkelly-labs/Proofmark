using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// An imported namespace's public types are named bare, as a C# <c>using</c> imports them: the namespace itself, never
/// its parents or children, and never the documented member's own. A name two imports hold is PM0521, naming each
/// qualified form; an import that names no namespace is PM0520. A <c>.claims</c> file imports for itself with
/// <c>using</c> lines above its first member.
/// </summary>
public sealed class ImportedNamespaces
{
    private const string Lib = """
        namespace Lib
        {
            public sealed record Root(int N);
        }

        namespace Lib.Time
        {
            public readonly record struct Span(int Days)
            {
                public static Span Zero => new(0);
            }

            public sealed class BadSpan : System.Exception { }
        }

        namespace Lib.Other
        {
            public readonly record struct Span(int Days);
        }

        namespace Lib.Calendar
        {
            public readonly record struct Day(int N)
            {
                /// <summary>Adds a span.</summary>
                /// <code>
                /// Day(1) -- Plus(Span(2)) --> Day(3)
                /// Day(1) -- Plus(Span.Zero) --> Day(1)
                /// Day(1) -- Plus(Lib.Time.Span(2)) --> Day(3)
                /// Day(1) -- Plus(Span(Root(2).N)) --> Day(3)
                /// </code>
                public Day Plus(Lib.Time.Span span) => new(N + span.Days);

                /// <summary>A day, never before the first.</summary>
                /// <code>
                /// Of(-1) --> throws BadSpan
                /// </code>
                public static Day Of(int n) => n < 0 ? throw new Lib.Time.BadSpan() : new(n);
            }
        }
        """;

    [Fact]
    public async Task An_imported_namespace_s_types_are_named_bare()
    {
        var generated = DocProject.Of(Lib).Generate("""
            [assembly: Proofmark.Testing.ProofmarkNamespace("Lib.Time")]
            [assembly: Proofmark.Testing.ProofmarkNamespace("Lib.Nope")]
            """);

        Assert.Equal(
            [
                "PM0520 /lib/Lib.cs(30,33): 'Root' is the type Lib.Root, which a claim names bare only when its namespace is imported or it is registered; write it qualified, Lib.Root, or import its namespace with [assembly: ProofmarkNamespace(\"Lib\")]",
                "PM0520 /tests/Test0.cs(2,12): 'Lib.Nope' in [assembly: ProofmarkNamespace] names no namespace of the project or the assemblies it references",
            ],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        // An imported exception type is named bare after throws, as any type is.
        Assert.Equal(4, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Fact]
    public void A_name_two_imports_hold_is_written_qualified()
    {
        var generated = DocProject.Of(Lib).Generate("""[assembly: Proofmark.Testing.ProofmarkNamespace("Lib.Time", "Lib.Other")]""");

        Assert.Equal(
            [
                "PM0521 /lib/Lib.cs(27,28): 'Span' is a type of more than one imported namespace; write Lib.Time.Span or Lib.Other.Span",
                "PM0521 /lib/Lib.cs(28,28): 'Span' is a type of more than one imported namespace; write Lib.Time.Span or Lib.Other.Span",
                "PM0521 /lib/Lib.cs(30,28): 'Span' is a type of more than one imported namespace; write Lib.Time.Span or Lib.Other.Span",
            ],
            generated.Diagnostics);
    }

    [Fact]
    public async Task A_claims_file_imports_with_using_lines_above_its_first_member()
    {
        var generated = DocProject.Of(Lib).GenerateClaims("""
            # Imports come first.
            using Lib.Time
            using Lib.Nope
            M:Lib.Calendar.Day.Plus(Lib.Time.Span)
                Day(1) -- Plus(Span(2)) --> Day(3)
            using Lib
            """);

        Assert.Equal(
            [
                "PM0529 /tests/claims/lib.claims(6,1): 'using Lib' comes after the first member; put each using line above it",
                "PM0520 /tests/claims/lib.claims(3,1): 'using Lib.Nope' names no namespace of the project or the assemblies it references",
            ],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        _ = Assert.Single(outcomes);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Fact]
    public void A_null_or_unfinished_registration_or_import_is_no_crash()
    {
        var generated = DocProject.Of(Lib).Generate("""
            [assembly: Proofmark.Testing.ProofmarkNamespace(null)]
            [assembly: Proofmark.Testing.ProofmarkNamespace((string)null, "Lib.Time")]
            [assembly: Proofmark.Testing.ProofmarkFunctions(null)]
            [assembly: Proofmark.Testing.ProofmarkNamespace(Nope)]
            """);

        Assert.Equal(
            [
                "PM0520 /lib/Lib.cs(30,33): 'Root' is the type Lib.Root, which a claim names bare only when its namespace is imported or it is registered; write it qualified, Lib.Root, or import its namespace with [assembly: ProofmarkNamespace(\"Lib\")]",
                "PM0520 /tests/Test0.cs(2,12): 'null' in [assembly: ProofmarkNamespace] names no namespace of the project or the assemblies it references",
            ],
            generated.Diagnostics);
    }
}
