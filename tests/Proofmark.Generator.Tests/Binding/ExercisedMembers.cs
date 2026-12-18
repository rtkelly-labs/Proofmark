using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A claim exercises its documented member: one that never calls it is PM0531, even when what it calls gives the same
/// value or calls the member inside. A call of the member anywhere in the claim exercises it (Add(Add(1, 2), 3)).
/// </summary>
public sealed class ExercisedMembers
{
    [Fact]
    public async Task A_claim_that_never_calls_its_member_is_PM0531()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public sealed record Other(int N)
            {
                public static Day Add(Day day, int n) => new(day.N + n);
            }

            public readonly record struct Day(int N)
            {
                /// <summary>Adds.</summary>
                /// <code>
                /// Add(Day(3), 1) --> Day(4)
                /// Day.Add(Day(3), 1) --> Day(4)
                /// Sum(Add(Day(3), 1), 0) --> Day(4)
                /// Other.Add(Day(3), 1) --> Day(4)
                /// Sum(Day(3), 1) --> Day(4)
                /// </code>
                public static Day Add(Day day, int n) => new(day.N + n);
            }
            """).Generate("""
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Other), typeof(Tags))]
            public static class Tags { public static Lib.Day Sum(Lib.Day day, int n) => Lib.Day.Add(day, n); }
            """);

        Assert.Equal(
            [
                $"PM0531 /lib/Lib.cs(15,9): '{WalkingSkeleton.Printed("Other.Add(Day(3), 1) --> Day(4)")}' calls Other.Add(Day, int), never Day.Add(Day, int): a claim exercises its documented member; write it as a call of Add",
                $"PM0531 /lib/Lib.cs(16,9): '{WalkingSkeleton.Printed("Sum(Day(3), 1) --> Day(4)")}' calls Tags.Sum(Day, int), never Day.Add(Day, int): a claim exercises its documented member; write it as a call of Add",
            ],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(3, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }
}
