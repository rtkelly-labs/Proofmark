using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Every documented member's claims give a test or a diagnostic, never nothing: an operator's claims run that operator
/// (one that runs another member is PM0531), a member no claim form documents is PM0532, a claim that uses a refused
/// definition names it (PM0533), a block that never closes is PM0534, and a Gherkin block in a doc comment is PM0522.
/// </summary>
public sealed class NothingSilent
{
    private const string Lib = """
        namespace Lib;

        public readonly record struct Money(long Cents)
        {
            /// <summary>Add.</summary>
            /// <code>
            /// Money(1) + Money(2) --> Money(3)
            /// Money(1) < Money(2) --> true
            /// </code>
            public static Money operator +(Money a, Money b) => new(a.Cents + b.Cents);

            /// <summary>Add cents.</summary>
            /// <code>
            /// Money(1) + 2 --> Money(3)
            /// Money(1) + Money(2) --> Money(3)
            /// </code>
            public static Money operator +(Money a, long b) => new(a.Cents + b);

            /// <summary>Less.</summary>
            /// <code>
            /// Money(1) < Money(2) --> true
            /// </code>
            public static bool operator <(Money a, Money b) => a.Cents < b.Cents;

            /// <summary>Greater.</summary>
            /// <code>
            /// Money(1) > Money(2) --> false
            /// </code>
            public static bool operator >(Money a, Money b) => a.Cents > b.Cents;

            /// <summary>Negated.</summary>
            /// <code>
            /// -Money(1) --> Money(-1)
            /// </code>
            public static Money operator -(Money a) => new(-a.Cents);

            /// <summary>Item.</summary>
            /// <code>
            /// Money(1) --> 1
            /// </code>
            public long this[int i] => Cents;

            /// <summary>Zero.</summary>
            /// <code>
            /// Zero --> Money(0)
            /// </code>
            public static readonly Money Zero = new(0);
        }

        public sealed class Tag(string name)
        {
            public string Name { get; } = name;

            /// <summary>Same name, ignoring case.</summary>
            /// <code>
            /// Tag("a") == Tag("A") --> true
            /// </code>
            public static bool operator ==(Tag a, Tag b) => string.Equals(a.Name, b.Name, System.StringComparison.OrdinalIgnoreCase);

            /// <summary>Different names.</summary>
            /// <code>
            /// Tag("a") != Tag("b") --> true
            /// </code>
            public static bool operator !=(Tag a, Tag b) => !(a == b);

            /// <summary>Renamed.</summary>
            /// <code>
            /// Tag("a") --> Tag("a")
            /// </code>
            public event System.Action? Renamed;

            /// <summary>Released.</summary>
            /// <code>
            /// Tag("a") --> Tag("a")
            /// </code>
            ~Tag() => Renamed?.Invoke();

            public override bool Equals(object? obj) => obj is Tag tag && this == tag;

            public override int GetHashCode() => 0;
        }

        public static class Calc
        {
            /// <summary>Twice.</summary>
            /// <code>
            /// (a = Nope + 1)
            /// (b = (1 +)
            /// (c = 2)
            /// (d = a + 1)
            /// Twice(a) --> 4
            /// Twice(d) --> 4
            /// Twice(b) --> 4
            /// Twice(c) --> 4
            /// [Nope(1), b] -- Size() --> 2
            /// [Nope(1), a] -- Size() --> 2
            /// </code>
            public static int Twice(int x) => x * 2;

            /// <summary>Size.</summary>
            public static int Size(int[] xs) => xs.Length;

            /// <summary>Half.</summary>
            /// <code>
            /// Half(4) --> 2
            public static int Half(int x) => x / 2;

            /// <summary>Third.</summary>
            /// <code lang="gherkin">
            /// Scenario: thirds
            ///   Then Third(9) --> 3
            /// </code>
            public static int Third(int x) => x / 3;
        }
        """;

    private const string Tags = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Tests.Tags))]

        namespace Tests
        {
            public static class Tags
            {
                public static Lib.Money Money(long cents) => new(cents);

                public static Lib.Tag Tag(string name) => new(name);
            }
        }
        """;

    [Fact]
    public async Task Every_documented_members_claims_give_a_test_or_a_diagnostic()
    {
        var generated = DocProject.Of(Lib).Generate(Tags);
        Assert.Equal(
            [
                $"PM0532 {DocProject.LibPath}(41,5): 'this[]' is an indexer, and a claim documents a method, constructor, operator or property, so its claims are not run; move them to one",
                $"PM0532 {DocProject.LibPath}(47,5): 'Zero' is a field, and a claim documents a method, constructor, operator or property, so its claims are not run; move them to one",
                $"PM0532 {DocProject.LibPath}(70,5): 'Renamed' is an event, and a claim documents a method, constructor, operator or property, so its claims are not run; move them to one",
                $"PM0532 {DocProject.LibPath}(76,5): '~Tag' is a finalizer, and a claim documents a method, constructor, operator or property, so its claims are not run; move them to one",
                $"PM0103 {DocProject.LibPath}(88,18): expected a value after '+', but the expression ended",
                $"PM0520 {DocProject.LibPath}(87,14): 'Nope' is not a definition, a lambda parameter, Calc.Twice(int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                $"PM0533 {DocProject.LibPath}(91,9): '{WalkingSkeleton.Printed("Twice(a) --> 4")}' uses a, whose definition at line 87 is refused, so the claim is not run; fix the definition",
                $"PM0533 {DocProject.LibPath}(92,9): '{WalkingSkeleton.Printed("Twice(d) --> 4")}' uses a, whose definition at line 87 is refused, so the claim is not run; fix the definition",
                $"PM0533 {DocProject.LibPath}(93,9): '{WalkingSkeleton.Printed("Twice(b) --> 4")}' uses b, whose definition at line 88 is refused, so the claim is not run; fix the definition",
                $"PM0520 {DocProject.LibPath}(95,10): 'Nope' is not a definition, a lambda parameter, Calc.Twice(int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                $"PM0520 {DocProject.LibPath}(96,10): 'Nope' is not a definition, a lambda parameter, Calc.Twice(int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]",
                $"PM0534 {DocProject.LibPath}(105,9): this <code> block has claims but never closes, so they are not run; end it with </code>",
                $"PM0522 {DocProject.LibPath}(110,9): a Gherkin block in a doc comment is not run as a test yet; write its scenarios as claims to run them",
                $"PM0531 {DocProject.LibPath}(8,9): '{WalkingSkeleton.Printed("Money(1) < Money(2) --> true")}' runs Money.operator <(Money, Money), not Money.operator +(Money, Money): a claim on an operator runs it; write it as the operator applied to operands of the types it takes",
                $"PM0531 {DocProject.LibPath}(15,9): '{WalkingSkeleton.Printed("Money(1) + Money(2) --> Money(3)")}' runs Money.operator +(Money, Money), not Money.operator +(Money, long): a claim on an operator runs it; write it as the operator applied to operands of the types it takes",
            ],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(
            [
                "Money_op_Addition_Claims.Line_7",
                "Money_op_Addition_Claims2.Line_14",
                "Money_op_LessThan_Claims.Line_21",
                "Money_op_GreaterThan_Claims.Line_27",
                "Money_op_UnaryNegation_Claims.Line_33",
                "Tag_op_Equality_Claims.Line_56",
                "Tag_op_Inequality_Claims.Line_62",
                "Calc_Twice_Claims.Line_94",
            ],
            outcomes.Keys);
        Assert.All(outcomes.Values, Assert.Null);
    }
}
