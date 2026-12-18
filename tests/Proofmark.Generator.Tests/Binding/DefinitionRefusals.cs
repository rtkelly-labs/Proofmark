using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A refused definition reports its own refusal at its line, once, whatever the claims that use it fail on first: a
/// claim that fails on the same name itself (<c>Day.Add(Other(start), period)</c>) never reaches the definition, and a
/// definition no claim uses is reported too. Each claim that uses one is PM0533, naming it.
/// </summary>
public sealed class DefinitionRefusals
{
    [Fact]
    public void A_refused_definition_is_reported_at_its_line_whatever_its_claims_fail_on()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public sealed record Other(int N);

            public readonly record struct Day(int N)
            {
                public static Day Add(Day day, int n) => new(day.N + n);

                public Day Plus(int n) => new(N + n);
            }
            """).GenerateClaims("""
            M:Lib.Day.Add(Lib.Day,System.Int32)
                (start = Other(1))
                (period = 2)
                (unused = Other(2))
                Day.Add(Other(start), period) --> start
            M:Lib.Day.Plus(System.Int32)
                (start = Other(1))
                (period = 2)
                start -- Plus(period) --> start
            """);

        const string Other = "'Other' is the type Lib.Other, which a claim names bare only when its namespace is imported or it is registered; write it qualified, Lib.Other, or import its namespace with [assembly: ProofmarkNamespace(\"Lib\")]";
        Assert.Equal(
            [
                $"PM0520 /tests/claims/lib.claims(2,14): {Other}",
                $"PM0520 /tests/claims/lib.claims(4,15): {Other}",
                $"PM0520 /tests/claims/lib.claims(5,13): {Other}",
                $"PM0520 /tests/claims/lib.claims(7,14): {Other}",
                $"PM0533 /tests/claims/lib.claims(9,5): '{WalkingSkeleton.Printed("start -- Plus(period) --> start")}' uses start, whose definition at line 7 is refused, so the claim is not run; fix the definition",
            ],
            generated.Diagnostics);
    }
}
