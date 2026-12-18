using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A fully qualified name binds exactly, with no registration: a public type of the library or a reference it names
/// can't be named by accident. The longest leading part that names a type is the type, the rest its members, as CEL's
/// selections resolve (<c>Lib.Time.Day.Units.Ten</c>). The documented member written bare, through its type or qualified
/// is the same pinned call, and a qualified call of another member is PM0531.
/// </summary>
public sealed class QualifiedNames
{
    private const string Lib = """
        namespace Lib.Time
        {
            public readonly record struct Day(int N)
            {
                /// <summary>Adds days, a hundred more for a long.</summary>
                /// <code>
                /// Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(104)
                /// Day.Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(104)
                /// Lib.Time.Day.Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(104)
                /// Lib.Time.Day.Add(Lib.Time.Day.Zero, Lib.Time.Day.Units.Ten) --> Lib.Time.Day(110)
                /// Lib.Time.Day.Add(Lib.Time.Day(-1), 1) --> throws Lib.Text.BadDay
                /// Lib.Time.Other.Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(2)
                /// Lib.Time.Day.Add(Lib.Text.Nope.Zero, 1) --> Lib.Time.Day(1)
                /// Lib.Time.Twin.Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(1)
                /// Lib.Time.Day.Nope.Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(1)
                /// Lib.Time.Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(1)
                /// Lib.Time.Day.Add(Lib.Time, 1) --> Lib.Time.Day(1)
                /// Lib.Time.Day.Add(Nope.Zero, 1) --> Lib.Time.Day(1)
                /// has(Lib.Time.Day.Zero) --> true
                /// Lib.Time.Day.Add(Lib.Time.Day.`Zero`, 1) --> Lib.Time.Day(101)
                /// </code>
                public static Day Add(Day day, long n) => day.N < 0 ? throw new Lib.Text.BadDay() : new(day.N + (int)n + 100);

                public static Day Add(Day day, int n) => new(day.N + n);

                public static Day Zero => new(0);

                public static class Units
                {
                    public const int Ten = 10;
                }
            }

            public sealed record Clock
            {
                /// <summary>A clock at an hour.</summary>
                /// <code>
                /// Lib.Time.Clock(3).Hour --> 3
                /// Lib.Time.Clock(3) --> Lib.Time.Clock(3)
                /// Lib.Time.Other.Clock(3) --> Lib.Time.Clock(3)
                /// (c = 3)
                /// c.Clock(3) --> Lib.Time.Clock(3)
                /// Lib.Time.Clock(Nope).Hour --> 3
                /// </code>
                public Clock(int hour) => Hour = hour;

                public int Hour { get; }
            }

            public static class Other
            {
                public static Day Add(Day day, int n) => new(day.N - n);
            }

            public static class Twin
            {
                public static Day Zero => new(0);
            }
        }

        namespace Lib.Text
        {
            public sealed class BadDay : System.Exception { }
        }
        """;

    [Fact]
    public async Task A_qualified_name_binds_exactly_and_needs_no_registration()
    {
        // The test project defines Lib.Time.Twin too, so the name is two assemblies' and C# could take neither.
        var generated = DocProject.Of(Lib).Generate("namespace Lib.Time { public static class Twin { } }");

        Assert.Equal(
            [
                "PM0520 /lib/Lib.cs(13,30): 'Lib.Text.Nope' is not a public type of the namespace Lib.Text",
                "PM0521 /lib/Lib.cs(14,13): 'Lib.Time.Twin' is defined by Lib and Lib.Tests; reference only one of them",
                "PM0520 /lib/Lib.cs(16,13): 'Lib.Time.Add' is not a public type of the namespace Lib.Time",
                "PM0520 /lib/Lib.cs(17,30): 'Lib.Time' is a namespace, not a value; write a type of it, such as Lib.Time.Name",
                "PM0520 /lib/Lib.cs(18,30): 'Nope' is not a definition, a lambda parameter, Day.Add(Day, long) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                "PM0522 /lib/Lib.cs(19,13): has(Lib.Time.Day.Zero) is not run as a test yet",
                "PM0520 /lib/Lib.cs(43,28): 'Nope' is not a definition, a lambda parameter, Clock.Clock(int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                $"PM0531 /lib/Lib.cs(12,13): '{WalkingSkeleton.Printed("Lib.Time.Other.Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(2)")}' calls Other.Add(Day, int), never Day.Add(Day, long): a claim exercises its documented member; write it as a call of Add",
                $"PM0524 /lib/Lib.cs(15,13): '{WalkingSkeleton.Printed("Lib.Time.Day.Nope.Add(Lib.Time.Day(3), 1) --> Lib.Time.Day(1)")}' does not compile against Day.Add(Day, long): 'Day' does not contain a definition for 'Nope'",
                $"PM0524 /lib/Lib.cs(40,13): '{WalkingSkeleton.Printed("Lib.Time.Other.Clock(3) --> Lib.Time.Clock(3)")}' does not compile against Clock.Clock(int): 'Other' does not contain a definition for 'Clock'",
                $"PM0524 /lib/Lib.cs(42,13): '{WalkingSkeleton.Printed("c.Clock(3) --> Lib.Time.Clock(3)")}' does not compile against Clock.Clock(int): 'int' does not contain a definition for 'Clock' and no accessible extension method 'Clock' accepting a first argument of type 'int' could be found (are you missing a using directive or an assembly reference?)",
            ],
            generated.Diagnostics);
        var source = string.Concat(generated.Sources.Values);
        // Bare, through its type or qualified, the documented overload is pinned: (long), not Add(Day, int).
        Assert.Equal(3, source.Split("global::Lib.Time.Day.Add(((global::Lib.Time.Day)(new global::Lib.Time.Day(3))), ((long)(1)))").Length - 1);
        Assert.Contains("typeof(Lib.Text.BadDay)", source, StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(8, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }
}
