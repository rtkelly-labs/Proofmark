using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A claim names a type it may construct (<c>Span(1)</c>), whose statics it may call (<c>Span.FromDays(1)</c>) and whose
/// enum members it may name (<c>Day.Monday</c>): the documented member's declaring type and the registered classes,
/// nothing else, so no name binds by accident. Another type of the library is a PM0520 that says it is a type.
/// </summary>
public sealed class TypeNames
{
    private const string Lib = """
        namespace Lib.Time;

        public enum Day { Monday, Tuesday }

        public static class Clock
        {
            public static Span Zero => new(0);
        }

        public static class Zones
        {
            public static Registry Tzdb { get; } = new();
        }

        public sealed class Registry
        {
            public string this[string id] => id.ToUpperInvariant();
        }

        public sealed record Span(int Days)
        {
            /// <summary>A span of days.</summary>
            /// <code>
            /// Span.FromDays(2) --> Span(2)
            /// FromDays(3) --> Span(3)
            /// </code>
            public static Span FromDays(int days) => new(days);

            /// <summary>A span of days, from a long.</summary>
            /// <code>
            /// Span.FromDays(2) --> Span(2)
            /// FromDays(4) --> Span(4)
            /// </code>
            public static Span FromDays(long days) => new((int)days);

            /// <summary>Its length.</summary>
            /// <code>
            /// Span(3) -- Length --> 3
            /// Span(3).Length --> 3
            /// Span(Nope) -- Length --> 3
            /// Span(3) -- Days --> 3
            /// 3 --> 3
            /// </code>
            public int Length => Days;

            /// <summary>Gives it back.</summary>
            /// <code>
            /// Same(Span(1)) --> Span(1)
            /// Span.Same(Span(1)) --> Span(1)
            /// Span.FromDays(1) --> Span(1)
            /// Nope2 --> Span(1)
            /// Nope3.Same(Span(1)) --> Span(1)
            /// Same(Date(2024, 1, 1)) --> Date(2024, 1, 1)
            /// </code>
            public static T Same<T>(T value) => value;

            /// <summary>Nothing.</summary>
            /// <code>
            /// Span.Zero --> Span(0)
            /// Zero --> Span(0)
            /// </code>
            public static Span Zero => new(0);
        }

        public readonly record struct Date(int Year, int Month, int Day)
        {
            /// <summary>The next day.</summary>
            /// <code>
            /// Date(2024, 2, 28) -- PlusDays(1) --> Date(2024, 2, 29)
            /// </code>
            public Date PlusDays(int days) => this with { Day = Day + days };

            /// <summary>Adds a span.</summary>
            /// <code>
            /// Date(2024, 2, 28) -- Plus(Span(1)) --> Date(2024, 2, 29)
            /// Date(2024, 2, 28) -- Plus(Span.FromDays(1)) --> Date(2024, 2, 29)
            /// </code>
            public Date Plus(Span span) => PlusDays(span.Days);

            /// <summary>The weekday.</summary>
            /// <code>
            /// Date(2024, 2, 26) -- Weekday --> Day.Monday
            /// Date(2024, 2, 26).Weekday --> Day.Monday
            /// </code>
            public Day Weekday => Day % 7 == 5 ? Lib.Time.Day.Monday : Lib.Time.Day.Tuesday;

            /// <summary>Makes a date.</summary>
            /// <code>
            /// 2024, 2, 29 -- Of() --> Date(2024, 2, 29)
            /// </code>
            public static Date Of(int y, int m, int d) => new(y, m, d);

            /// <summary>The earliest date.</summary>
            /// <code>
            /// (london = Zones.Tzdb["eu"])
            /// Date.Min.PlusDays(1) --> Date(1, 1, 2)
            /// Date.Min.Plus(Span.FromDays(1)).Day --> 2
            /// london + Date.Min.Year --> "EU1"
            /// </code>
            public static Date Min => new(1, 1, 1);

            /// <summary>The day before.</summary>
            /// <code>
            /// Date.Minus(1) --> Date(1, 1, 1)
            /// </code>
            public Date Minus(int days) => PlusDays(-days);
        }
        """;

    [Fact]
    public async Task A_claim_names_its_declaring_type_and_the_registered_classes()
    {
        var generated = DocProject.Of(Lib).Generate("""
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Time.Span), typeof(Lib.Time.Day), typeof(Lib.Time.Clock), typeof(Lib.Time.Zones))]
            """);
        Assert.Equal(
            [
                "PM0520 /lib/Lib.cs(40,14): 'Nope' is not a definition, a lambda parameter, Span.Length or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                "PM0520 /lib/Lib.cs(51,9): 'Nope2' is not a definition, a lambda parameter, Span.Same<T>(T) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                "PM0520 /lib/Lib.cs(52,9): 'Nope3' is not a definition, a lambda parameter, Span.Same<T>(T) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                "PM0520 /lib/Lib.cs(53,14): 'Date' is the type Lib.Time.Date, which a claim names bare only when its namespace is imported or it is registered; write it qualified, Lib.Time.Date, or import its namespace with [assembly: ProofmarkNamespace(\"Lib.Time\")]",
                "PM0521 /lib/Lib.cs(60,9): 'Zero' is registered by Span and Clock; write Lib.Time.Span.Zero or Lib.Time.Clock.Zero, or register only one of them",
                $"PM0531 /lib/Lib.cs(41,9): '{WalkingSkeleton.Printed("Span(3) -- Days --> 3")}' reads Span.Days, never Span.Length: a claim on a property reads it; write it as the property of a value, such as x -- Length",
                $"PM0531 /lib/Lib.cs(42,9): '{WalkingSkeleton.Printed("3 --> 3")}' reads 3, never Span.Length: a claim on a property reads it; write it as the property of a value, such as x -- Length",
                // A claim exercises its documented member: a static of its type is another member.
                $"PM0531 /lib/Lib.cs(50,9): '{WalkingSkeleton.Printed("Span.FromDays(1) --> Span(1)")}' calls Span.FromDays(int), never Span.Same<T>(T): a claim exercises its documented member; write it as a call of Same",
                // An instance member called through its type is C#'s to refuse, never the documented call.
                $"PM0524 /lib/Lib.cs(104,9): '{WalkingSkeleton.Printed("Date.Minus(1) --> Date(1, 1, 1)")}' does not compile against Date.Minus(int): An object reference is required for the non-static field, method, or property 'Date.Minus(int)'",
            ],
            generated.Diagnostics);
        var source = string.Concat(generated.Sources.Values);
        // Called through its own type, the documented overload is pinned as its bare call is: (long), not FromDays(int).
        Assert.Contains("global::Lib.Time.Span.FromDays(((long)(2)))", source, StringComparison.Ordinal);
        Assert.Contains("(new global::Lib.Time.Date(2024, 2, 28)).Plus(global::Lib.Time.Span.FromDays(1))", source, StringComparison.Ordinal);
        Assert.Contains("() => global::Lib.Time.Day.Monday", source, StringComparison.Ordinal);
        var outcomes = await generated.RunTests();
        Assert.Equal(18, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Fact]
    public void An_unregistered_type_s_name_says_it_is_a_type()
    {
        var generated = DocProject.Of(Lib).Generate();

        Assert.Contains(
            generated.Diagnostics,
            diagnostic => diagnostic.EndsWith(": 'Span' is the type Lib.Time.Span, which a claim names bare only when its namespace is imported or it is registered; write it qualified, Lib.Time.Span, or import its namespace with [assembly: ProofmarkNamespace(\"Lib.Time\")]", StringComparison.Ordinal));

    }
}
