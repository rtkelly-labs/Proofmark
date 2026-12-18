using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// An outcome's holes: <c>_</c> as a list's item, a map's value or a call's argument matches any value, and a call with
/// holes matches a value projected as its tagged tuple, or, all holes, a value of its result type.
/// </summary>
public sealed class OutcomeHoles
{
    private const string Library = """
        namespace Lib;

        public sealed record Failure(string Message);

        public sealed class Outcome(object? value, string message)
        {
            public object? Value => value;

            public string Message => message;
        }

        public sealed class Opt(int value)
        {
            public int Value => value;
        }

        public sealed class Duo(int a, int b)
        {
            public int A => a;

            public int B => b;
        }

        public sealed record Two(int A, int B);

        public static class Tags
        {
            public static Outcome Ok(object value) => new(value, "");

            public static Failure Fail(string message) => new(message);

            public static Opt Some(int value) => new(value);

            public static Duo Both(int a, int b) => new(a, b);

            public static Two Pair(int a, int b) => new(a, b);

            [Proofmark.Testing.ProofmarkProjection]
            public static object CompareAs(Outcome outcome) => outcome.Value is { } value ? ("Ok", value) : new Failure(outcome.Message);

            [Proofmark.Testing.ProofmarkProjection]
            public static object CompareAs(Opt opt) => ("Some", opt.Value);

            [Proofmark.Testing.ProofmarkProjection]
            public static object CompareAs(Duo duo) => ("Both", duo.A, duo.B);
        }

        public static class Api
        {
            /// <summary>Parses.</summary>
            /// <code>
            /// Parse("1") --> Ok(_)
            /// Parse("x") --> Fail(_)
            /// Parse("x") --> Failure(_)
            /// Parse("1") --> Ok(1)
            /// Parse("1") --> Fail(_)
            /// Parse("x") --> Ok(_)
            /// </code>
            public static Outcome Parse(string text) => int.TryParse(text, out var n) ? new(n, "") : new(null, "not a number");

            /// <summary>Nests.</summary>
            /// <code>
            /// Nest(1) --> Ok(Some(_))
            /// Nest(1) --> Ok(Some(1))
            /// </code>
            public static Outcome Nest(int n) => new(new Opt(n), "");

            /// <summary>Splits.</summary>
            /// <code>
            /// Split("1,2,3") --> [_, 2, _]
            /// Split("1,2") --> [_, 2, _]
            /// Split("1,3,3") --> [_, 2, _]
            /// </code>
            public static System.Collections.Generic.List<int> Split(string text) => [.. System.Linq.Enumerable.Select(text.Split(','), int.Parse)];

            /// <summary>Pairs.</summary>
            /// <code>
            /// Pairs(1) --> {"a": _}
            /// Pairs(1) --> {"a": _, "b": 1}
            /// Pairs(1) --> {"b": _}
            /// </code>
            public static System.Collections.Generic.Dictionary<string, int> Pairs(int a) => new() { ["a"] = a };

            /// <summary>Makes a duo.</summary>
            /// <code>
            /// Make(1, 2) --> Both(_, 2)
            /// Make(1, 2) --> Both(_, 3)
            /// Make(1, 2) --> Both(_, _)
            /// </code>
            public static Duo Make(int a, int b) => new(a, b);

            /// <summary>Applies; a lambda's parameter _ is a parameter, not a hole.</summary>
            /// <code>
            /// Apply(_ => 5) --> 5
            /// </code>
            public static int Apply(System.Func<int, int> f) => f(0);
        }
        """;

    [Fact]
    public async Task A_hole_matches_any_value_where_it_stands()
    {
        var generated = DocProject.Of(Library).Generate("""
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tags))]
            [assembly: Proofmark.Testing.ProofmarkNamespace("Lib")]
            """);

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                ("Api_Apply_Claims.Line_94", null),
                ("Api_Make_Claims.Line_86", null),
                ("Api_Make_Claims.Line_87", $"PM0501 {WalkingSkeleton.Printed("Make(1, 2) --> Both(_, 3)")} does not hold: it gave (\"Both\", 1, 2)"),
                ("Api_Make_Claims.Line_88", null),
                ("Api_Nest_Claims.Line_63", null),
                ("Api_Nest_Claims.Line_64", null),
                ("Api_Pairs_Claims.Line_78", null),
                ("Api_Pairs_Claims.Line_79", $"PM0501 {WalkingSkeleton.Printed("Pairs(1) --> {\"a\": _, \"b\": 1}")} does not hold: it gave {{\"a\": 1}}"),
                ("Api_Pairs_Claims.Line_80", $"PM0501 {WalkingSkeleton.Printed("Pairs(1) --> {\"b\": _}")} does not hold: it gave {{\"a\": 1}}"),
                ("Api_Parse_Claims.Line_52", null),
                ("Api_Parse_Claims.Line_53", null),
                ("Api_Parse_Claims.Line_54", null),
                ("Api_Parse_Claims.Line_55", null),
                ("Api_Parse_Claims.Line_56", $"PM0501 {WalkingSkeleton.Printed("Parse(\"1\") --> Fail(_)")} does not hold: it gave (\"Ok\", 1)"),
                ("Api_Parse_Claims.Line_57", $"PM0501 {WalkingSkeleton.Printed("Parse(\"x\") --> Ok(_)")} does not hold: it gave Failure {{ Message = not a number }}"),
                ("Api_Split_Claims.Line_70", null),
                ("Api_Split_Claims.Line_71", $"PM0501 {WalkingSkeleton.Printed("Split(\"1,2\") --> [_, 2, _]")} does not hold: it gave [1, 2]"),
                ("Api_Split_Claims.Line_72", $"PM0501 {WalkingSkeleton.Printed("Split(\"1,3,3\") --> [_, 2, _]")} does not hold: it gave [1, 3, 3]"),
            ],
            outcomes.OrderBy(outcome => outcome.Key, StringComparer.Ordinal).Select(outcome => (outcome.Key, outcome.Value?.Message)));
    }

    [Fact]
    public void A_hole_stands_only_where_any_value_will_do()
    {
        var generated = DocProject.Of([("/lib/Lib.cs", Library), ("/lib/More.cs", """
            namespace Lib;

            public static class More
            {
                /// <summary>Checks.</summary>
                /// <code>
                /// Check("1") --> _
                /// Check(_) --> Ok(1)
                /// Check("1") --> Ok(_ + 1)
                /// Check("1") --> Pair(_, 2)
                /// Check("1") --> Ok(value: _)
                /// Check("1") --> Nope(_)
                /// Check("1") --> Twice(_)
                /// Check("1") --> Ok([_, Nope])
                /// Check("1") --> Check(_)
                /// </code>
                public static Outcome Check(string text) => Api.Parse(text);
            }

            public static class Once
            {
                public static Failure Twice(string message) => new(message);
            }

            public static class Again
            {
                public static Failure Twice(string message) => new(message);
            }
            """)]).Generate("""
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tags), typeof(Lib.Once), typeof(Lib.Again))]
            [assembly: Proofmark.Testing.ProofmarkNamespace("Lib")]
            """);

        const string Misplaced = "'_' matches any value only in an outcome, as a list's item, a map's value or a call's argument, such as Fail(_)";
        Assert.Equal(
            [
                "PM0522 /lib/More.cs(7,24): '--> _' says nothing about what the call gives; claim a value, or a pattern whose holes stand inside it, such as Ok(_) or [_, 2]",
                $"PM0522 /lib/More.cs(8,15): {Misplaced}",
                $"PM0522 /lib/More.cs(9,27): {Misplaced}",
                "PM0522 /lib/More.cs(10,24): 'Pair(…)' with holes and values matches a value projected as (\"Pair\", …), and Two has no projection; write every argument as _, or project Two as a tagged tuple",
                "PM0522 /lib/More.cs(11,24): 'Ok(…)' with holes takes its arguments in order; write them without names",
                "PM0520 /lib/More.cs(12,24): 'Nope' is not a definition, a lambda parameter, More.Check(string) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                "PM0521 /lib/More.cs(13,24): 'Twice' is registered by Once and Again; write Lib.Once.Twice or Lib.Again.Twice, or register only one of them",
                "PM0520 /lib/More.cs(14,31): 'Nope' is not a definition, a lambda parameter, More.Check(string) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
            ],
            generated.Diagnostics);
    }
}
