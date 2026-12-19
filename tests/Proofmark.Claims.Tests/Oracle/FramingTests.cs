extern alias CelOracleTests;

using CelOracleTests::Proofmark.Cel.Tests.Oracle;
using Xunit;

namespace Proofmark.Claims.Tests.Oracle;

public sealed class FramingTests
{
    [Fact]
    public void Both_passes_agree_in_every_gherkin_state()
    {
        var parser = new SlrParser();
        var framing = new TableFraming(parser);
        var hosts = new HostChecks(new ProductionFraming(), framing, new CelOracle(new ProductionSyntax(), parser));
        _ = CheckCorpus(hosts);
        Assert.Equal(24, framing.Visited.Count);
    }

    [Fact]
    public void Moving_a_slice_is_detected()
    {
        var production = new ProductionSyntax();
        var hosts = new HostChecks(new ProductionFraming(), new Misplaced(), new CelOracle(production, production));
        Assert.Throws<InvalidOperationException>(() => hosts.Check("x --> y", Host.Line));
    }

    private sealed class Misplaced : IFramingParser
    {
        public Frame Parse(string text, Host host) => new([new("operation", "x", new(1, 2)), new("outcome", "y", new(1, 7))], []);
    }

    internal static HashSet<string> CheckCorpus(HostChecks hosts)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        void Line(string text, Func<ClaimLineResult, bool> accepts)
        {
            var result = ClaimParser.ParseLine(text, new(1, 1));
            Assert.True(accepts(result), text);
            codes.UnionWith(hosts.Check(text, Host.Line).Diagnostics.Select(d => d.Code));
        }

        Line("2, 3 -- Add() --> 5", r => r.Line is Claim && r.Diagnostics.Count == 0);
        Line("2, 3 ── Add() ──▶ 5", r => r.Line is Claim && r.Diagnostics.Count == 0);
        Line("2, 3 ──Add()──▶ 5", r => r.Line is Claim && r.Diagnostics.Count == 0);
        Line("2, 3 -- Add() --> 1--2", r => r.Line is Claim && r.Diagnostics.Count == 0 && ((Claim)r.Line!).When.Operation.Text == "Add()");
        Line("2, 3 --Add()--> 5", r => r.Line is ClaimProse && r.Diagnostics.Count == 0);
        Line("a ──-- f() --> 1", r => r.Diagnostics.Any(d => d.Code == "PM0620"));
        Line("(two = 2)", r => r.Line is ClaimDefinition && r.Diagnostics.Count == 0);
        Line("(f = x => x + 1)", r => r.Line is ClaimDefinition && r.Diagnostics.Count == 0);
        Line("a: 2, 3 -- Add() --> 5", r => r.Line is Claim c && c.When.Inputs.Count == 2 && c.When.Inputs[0].Name?.Text == "a");
        Line("f() --> 1    given g() == 1    (x not called)", r => r.Line is Claim c && c.Given.Count == 1 && c.Notes.Count == 1);
        Line("f() --> [1,    2]", r => r.Line is Claim && r.Diagnostics.Count == 0);
        Line("f() --> \"a    b\"", r => r.Line is Claim && r.Diagnostics.Count == 0);
        Line("f() --> 5    (it's fine)", r => r.Line is Claim && r.Diagnostics.Count == 0);
        Line("f() --> 5    (log(1) runs)", r => r.Diagnostics.Any(d => d.Code == "PM0510"));
        Line("await f(1) --> 1", r => r.Diagnostics.Any(d => d.Code == "PM0511"));
        Line("a -- f(a) -- g() --> 1", r => r.Diagnostics.Any(d => d.Code == "PM0620"));
        Line("a -- --> 1", r => r.Diagnostics.Any(d => d.Code == "PM0621"));
        Line("f() -->", r => r.Diagnostics.Any(d => d.Code == "PM0622"));
        Line("f() --> 1    given", r => r.Diagnostics.Any(d => d.Code == "PM0623"));
        Line("a, , b -- f() --> 1", r => r.Diagnostics.Any(d => d.Code == "PM0624"));
        Line("f() --> 1    given g() -->", r => r.Diagnostics.Any(d => d.Code == "PM0625"));
        Line("f([a -- b]) --> 1", r => r.Line is Claim c && c.When.Operation.Text == "f([a -- b])");

        var duplicate = ClaimParser.ParseBlock("(d = 2)\n(d = 3)", new(1, 1));
        _ = codes.Add(Assert.Single(duplicate.Diagnostics).Code);
        Assert.Contains("PM0628", codes);

        void Scenario(string feature, string? expected)
        {
            hosts.Check(feature, Host.Gherkin);
            var result = ScenarioParser.Parse(feature);
            var found = result.Diagnostics.Select(d => d.Code).ToArray();
            codes.UnionWith(found);
            if (expected is null)
            {
                Assert.Empty(found);
                Assert.NotEmpty(result.Claims);
            }
            else
            {
                Assert.Contains(expected, found);
            }
        }

        void Gherkin(string feature, string? expected)
        {
            var found = hosts.Check(feature, Host.Gherkin).Diagnostics.Select(d => d.Code).ToArray();
            codes.UnionWith(found);
            if (expected is null)
            {
                Assert.Empty(found);
            }
            else
            {
                Assert.Contains(expected, found);
            }
        }

        Scenario("""
            Feature: Pay
              Scenario: ok
                Given load() --> Ok()
                When pay()
                Then Ok(1)
            """, null);

        Scenario("""
            Feature: f
              Scenario: s
                When f()
                When g()
                Then 1
            """, "PM0601");

        Scenario("""
            Feature: f
              Scenario: s
                Given the card is declined
                When f()
                Then 1
            """, "PM0602");

        Scenario("""
            Feature: f
              Scenario Outline: s
                When f(<x>)
                Then 1
                Examples:
                  | answer |
                  | 1      |
            """, "PM0603");

        Scenario("""
            Feature: f
              Scenario: s
                Given a() == 1
            """, "PM0604");

        Scenario("""
            Feature: f
              Scenario: s
                When f()
            """, "PM0605");

        Scenario("""
            Feature: f
              Scenario: s
                When f()
                Given a() == 1
                Then 1
            """, "PM0606");

        Scenario("""
            Feature: f
              Scenario: s
                And a() == 1
                When f()
                Then 1
            """, "PM0607");

        Scenario("""
            Feature: f
              Background:
                When f()
              Scenario: s
                When g()
                Then 1
            """, "PM0608");

        Scenario("""
            Feature: f
              Scenario: s
                When f()
                  | a |
                Then 1
            """, "PM0609");

        Scenario(""""
            Feature: f
              Scenario: s
                When f()
                  """
                  text
                  """
                Then 1
            """", "PM0609");

        Scenario(""""
            Feature: f
              Scenario: s
                When f()
                  """
                  text
            """", "PM0611");

        Scenario("""
            Feature: f
              Scenario: s
                When f()
                  | a |
                  | b | c |
                Then 1
            """, "PM0612");

        Scenario("""
            @a b
            Feature: f
              Scenario: s
                When f()
                Then 1
            """, "PM0613");

        Scenario("""
            # language: fr
            Feature: f
              Scenario: s
                When f()
                Then 1
            """, "PM0614");

        Scenario("not gherkin", "PM0610");

        Scenario("""
            Feature: f
              Scenario: s
                When f() --> 1
                Then 1
            """, "PM0626");

        Scenario("Feature: f\n  Scenario: s\n    When f()\n    Then ", "PM0627");

        Scenario("""
            Feature: f
              Background:
                Given (d = 1)
                Given (d = 2)
              Scenario: s
                When f()
                Then 1
            """, "PM0628");

        Scenario("""
            Feature: f
              Scenario Outline: s
                When f()
                Then 1
                Examples:
                  | the result |
                  | 1          |
            """, "PM0630");

        Scenario("""
            Feature: f
              Scenario Outline: s
                Given answer == 1
                When f()
                Then 1
                Examples:
                  | answer |
                  | 1      |
            """, "PM0631");

        Scenario("""
            Feature: Checkout
              @smoke
              Scenario Outline: Pay
                When pay(<amount>)
                Then <answer>
                Examples:
                  | amount | answer |
                  | 1      | Ok(1)  |
                  | 2      | Ok(2)  |
            """, null);

        Scenario("""
            Feature: Pets
              Background:
                Given createStore() --> Created
              Rule: Adoption
                Background:
                  Given createPet(NewPet("Rex")) --> Created
                Scenario: Adopt Rex
                  Some description text
                  When adopt("Rex")
                  Then Adopted
            """, null);

        Scenario("""
            Feature: f
              # comment
              @ruleTag
              Rule: r
                @scenarioTag
                Scenario: s
                  When f()
                  Then 1
            """, null);

        Gherkin("""
            # a comment
            @feature
            Feature: Checkout
              description line
              Rule: Cards
                Background:
                  Given base()
                @scenario
                Scenario: Pay
                  When pay()
                  Then Ok()
            """, null);

        Gherkin(""""
            Feature: f
              Scenario: s
                When f()
                  """json
                  {"a": 1}
                  """
                Then 1
            """", null);
        hosts.Check("# language: en\n@demo\nFeature: f\nRule: r\n  details\n  Scenario: s\n    Given f()\n      | a |\n      ```\n      Scenario: body\n      ```\n    When g()\n      \"\"\"\n      text\n      \"\"\"\n      | x |\n    Then 2\n    @examples\n    # comment\n    Examples:\n      description\n      | a |", Host.Gherkin);

        hosts.Check("""
            Feature: states
              Background:
                A background description
                Given setup() --> Ok()
              @sample # delayed tag
              Scenario: Add
                When x: 2, 3 -- Add()
                Then 5
            """, Host.Gherkin);

        return codes;
    }

    [Fact]
    public void Header_and_type_recognizers_agree()
    {
        static void Header(string input, bool expected) => Assert.Equal(expected, HeaderOracle.Compare(input));
        static void Type(string input, bool expected) => Assert.Equal(expected, HeaderOracle.Compare(input, true));

        Header("MoreEnumerable.Batch", true);
        Header("MoreEnumerable.Batch(_, int, _)", true);
        Header("MoreEnumerable.Batch[_, _](_, _)", true);
        Header("IPattern[_].Parse", true);
        Header("Instant.operator ==", true);
        Header("Money.operator +(Money, long)", true);
        Header("Money.implicit operator decimal", true);
        Header("Money.explicit operator decimal", true);
        Header("Instant.IComparable.CompareTo", true);
        Header("NodaTime.LocalDate(_, _, _)", true);
        Header("M:Lib.Calc.Add(System.Int32,System.Int32)", false);
        Header("Lib.Calc.Add(", false);
        Header("Lib..Add", false);
        Header("Lib.Calc.operator ???", false);
        Header("", false);
        Type("int", true);
        Type("NodaTime.LocalDate", true);
        Type("Func[_, int]", true);
        Type("System.Collections.Generic.Dictionary[string, list]", true);
        Type("int[]", true);
        Type("int[,]", true);
        Type("long?", true);
        Type("_", true);
        Type("Func[_,", false);
    }
}
