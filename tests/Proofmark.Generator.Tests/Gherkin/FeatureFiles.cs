using CsCheck;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Emit;
using Proofmark.Generator.Gherkin;
using Proofmark.Generator.Model;
using Proofmark.Scenarios;
using Xunit;

namespace Proofmark.Generator.Tests.Gherkin;

/// <summary>
/// A feature's scenarios become tests whose names and traits are visible in the test explorer: a method named after
/// each title, a display name from feature to scenario, and a trait for every tag above the test.
/// </summary>
public sealed class FeatureFiles
{
    [Theory]
    [InlineData("Pay with a declined card", 3, "PayWithADeclinedCard")]
    [InlineData("pay   twice -- quickly!", 3, "PayTwiceQuickly")]
    [InlineData("2 items, 1 coupon", 3, "_2Items1Coupon")]
    [InlineData("Café crème", 3, "CaféCrème")]
    [InlineData("camelCase stays", 3, "CamelCaseStays")]
    [InlineData("", 12, "ScenarioAtLine12")]
    [InlineData("--- !", 7, "ScenarioAtLine7")]
    public void A_scenario_title_names_its_test_method(string title, int line, string method) =>
        Assert.Equal(method, GherkinNames.MethodName(title, line));

    [Theory]
    [InlineData("Pay|Refund", "Pay|Refund")]
    [InlineData("Pay|Pay|Pay", "Pay|Pay_2|Pay_3")]
    [InlineData("Pay|Pay|Pay_2", "Pay|Pay_3|Pay_2")]
    [InlineData("Pay_2|Pay|Pay", "Pay_2|Pay|Pay_3")]
    public void Repeated_titles_get_the_first_free_suffix(string names, string unique) =>
        Assert.Equal(unique.Split('|'), GherkinNames.Unique(names.Split('|')));

    [Theory]
    [InlineData("ToString|Pay", "ToString_2|Pay_2")]
    [InlineData("CheckoutFeature|Refund", "CheckoutFeature_2|Refund")]
    [InlineData("Pay|Pay", "Pay_2|Pay_3")]
    public void Reserved_names_are_never_given_to_a_test(string names, string unique) =>
        Assert.Equal(unique.Split('|'), GherkinNames.Unique(names.Split('|'), "CheckoutFeature", "ToString", "Pay"));

    [Theory]
    [InlineData("Checkout", 1, "CheckoutFeature")]
    [InlineData("2 step checkout", 1, "_2StepCheckoutFeature")]
    [InlineData("", 4, "FeatureAtLine4")]
    [InlineData("-- !", 4, "FeatureAtLine4")]
    public void A_feature_title_names_its_test_class(string title, int line, string className) =>
        Assert.Equal(className, GherkinNames.ClassName(title, line));

    [Fact]
    public void A_scenario_never_takes_its_class_s_name_or_hides_an_object_member()
    {
        var tests = Plan("""
            Feature: Checkout
              Scenario: Checkout feature
                When pay()
                Then Ok()
              Scenario: To string
                When pay()
                Then Ok()
            """);

        Assert.Equal(["CheckoutFeature_2", "ToString_2"], tests.Select(t => t.MethodName));
    }

    [Theory]
    [InlineData("Checkout", "Declined cards", "Pay", "Checkout › Declined cards › Pay")]
    [InlineData("Checkout", "", "Pay", "Checkout › Pay")]
    [InlineData("  Checkout ", "   ", " Pay ", "Checkout › Pay")]
    [InlineData("", "", "Pay", "Pay")]
    [InlineData("Checkout", null, "Pay", "Checkout › Pay")]
    public void A_display_name_runs_from_feature_to_scenario(string feature, string? rule, string scenario, string display) =>
        Assert.Equal(display, GherkinNames.DisplayName(feature, rule, scenario));

    [Theory]
    [InlineData("@smoke", "Category=smoke")]
    [InlineData("smoke", "Category=smoke")]
    [InlineData("@owner:payments", "owner=payments")]
    [InlineData("@issue:PM:12", "issue=PM:12")]
    [InlineData("@:odd", "Category=:odd")]
    [InlineData("@odd:", "Category=odd:")]
    public void A_tag_is_a_category_or_a_named_trait(string tag, string trait) =>
        Assert.Equal(trait, Show(GherkinTraits.FromTag(tag)));

    [Fact]
    public void A_test_carries_every_level_s_tags_once_outermost_first()
    {
        var traits = GherkinTraits.FromTags(
            ["@checkout", "@owner:payments"],
            ["@smoke"],
            ["@smoke", "@slow", "@checkout"],
            ["@owner:payments", "@declined"]);

        Assert.Equal(
            ["Category=checkout", "owner=payments", "Category=smoke", "Category=slow", "Category=declined"],
            traits.Select(Show));
    }

    [Fact]
    public void A_scenario_is_one_test_named_from_feature_to_scenario()
    {
        var test = Assert.Single(Plan("""
            Feature: Checkout
              Scenario: Pay with a declined card
                When _orders.Place(cart, card)
                Then Err(Declined)
            """));

        Assert.Equal(("PayWithADeclinedCard", "Checkout › Pay with a declined card", 2, false, 0), (test.MethodName, test.DisplayName, test.Location.Line, test.IsOutline, test.Rows.Count));
        Assert.Equal("_orders.Place(cart, card)", test.Claim.When.Operation.Text);
    }

    [Fact]
    public void A_test_runs_its_claim_with_background_givens_first()
    {
        var tests = Plan("""
            Feature: Pets
              Background:
                Given createStore() ──▶ Created
              Rule: Adoption
                Background:
                  Given createPet(NewPet("Rex")) ──▶ Created
                Scenario: Adopt Rex
                  Given vet() == Ok()
                  When adopt("Rex")
                  Then Adopted
            """);

        Assert.Equal(
            ["createStore() ──▶ Created", "createPet(NewPet(\"Rex\")) ──▶ Created", "vet() == Ok()"],
            Assert.Single(tests).Claim.Given.Select(g => g.Text.Text));
        Assert.Equal("Pets › Adoption › Adopt Rex", tests[0].DisplayName);
    }

    [Fact]
    public void An_outline_is_a_theory_with_a_row_per_examples_row()
    {
        var test = Assert.Single(Plan("""
            Feature: Checkout
              Scenario Outline: Pay
                When _payments.Charge(card, amount)
                Then <answer>
                Examples: Declined
                  | answer        |
                  | Err(Declined) |
                  | Err(Expired)  |
                Examples:
                  | answer |
                  | Ok()   |
            """));

        Assert.True(test.IsOutline);
        Assert.Equal(
            [
                "1 Checkout › Pay [row 1: answer = Err(Declined)] at 7:9",
                "2 Checkout › Pay [row 2: answer = Err(Expired)] at 8:9",
                "1 Checkout › Pay [row 1: answer = Ok()] at 11:9",
            ],
            test.Rows.Select(r => r.Number + " " + r.DisplayName + " at " + r.Location.Line + ":" + r.Location.Column));
        Assert.All(test.Rows, r => Assert.Equal(["answer"], r.Columns));
        Assert.NotNull(test.Rows[0].Cells[0].Expression);
    }

    [Fact]
    public void Tags_become_traits_on_the_test_and_examples_tags_on_their_rows()
    {
        var test = Assert.Single(Plan("""
            @checkout
            Feature: Checkout
              @owner:payments
              Rule: Cards
                @smoke @checkout
                Scenario Outline: Pay
                  When charge()
                  Then <answer>
                  @declined @smoke
                  Examples:
                    | answer        |
                    | Err(Declined) |
            """));

        Assert.Equal(["Category=checkout", "owner=payments", "Category=smoke"], test.Traits.Select(Show));
        Assert.Equal(["Category=declined"], Assert.Single(test.Rows).Traits.Select(Show));
    }

    [Fact]
    public void Scenarios_with_the_same_title_get_distinct_methods()
    {
        var tests = Plan("""
            Feature: Checkout
              Scenario: Pay
                When pay()
                Then Ok()
              Rule: Again
                Scenario: Pay
                  When pay()
                  Then Ok()
              Scenario:
                When pay()
                Then Ok()
            """);

        Assert.Equal(["Pay", "Pay_2", "ScenarioAtLine9"], tests.Select(t => t.MethodName));
    }

    [Fact]
    public void A_planned_outline_becomes_a_theory_case_whose_rows_point_at_their_examples()
    {
        var test = Assert.Single(Plan("""
            @checkout
            Feature: Checkout
              Scenario Outline: Pay
                When charge()
                Then <answer>
                @declined
                Examples:
                  | answer        |
                  | Err(Declined) |
            """));

        var testCase = GherkinCases.Case(
            test,
            position => GherkinCases.Spot("Checkout.feature", position),
            step => "Run(" + step.Text + ");",
            EquatableArray.Of(new TestParameter("global::System.String", "answer")),
            row => EquatableArray.Of("\"" + row.Cells[0].Text + "\""));

        Assert.Equal(
            new TestCase(
                "Pay",
                "Checkout › Pay",
                EquatableArray.Of(new TestTrait("Category", "checkout")),
                EquatableArray.Of(
                    new TestStatement("Run(charge());", new SourceSpot("Checkout.feature", 4, 10)),
                    new TestStatement("Run(<answer>);", new SourceSpot("Checkout.feature", 5, 10))),
                new SourceSpot("Checkout.feature", 3, 3))
            {
                Parameters = EquatableArray.Of(new TestParameter("global::System.String", "answer")),
                Rows = EquatableArray.Of(
                    new TestRow("Checkout › Pay [row 1: answer = Err(Declined)]", EquatableArray.Of("\"Err(Declined)\""), new SourceSpot("Checkout.feature", 9, 9))
                    {
                        Traits = EquatableArray.Of(new TestTrait("Category", "declined")),
                    }),
            },
            testCase);
    }

    [Fact]
    public void Each_step_is_emitted_at_its_own_line_background_givens_included()
    {
        var test = Assert.Single(Plan("""
            Feature: Pets
              Background:
                Given createStore() ──▶ Created
              Scenario: Adopt Rex
                Given vet() == Ok()
                When adopt("Rex")
                Then Adopted
            """));

        var testCase = GherkinCases.Case(
            test,
            position => GherkinCases.Spot("/specs/pets.feature", position),
            step => "Step(" + XunitV3Emitter.Literal(step.Text) + ");",
            EquatableArray<TestParameter>.Empty,
            _ => EquatableArray<string>.Empty);

        Assert.Equal("""
            // <auto-generated/>
            #nullable enable

            namespace Pets.Tests
            {
                public sealed class Pets
                {
                    [global::Xunit.Fact(DisplayName = "Pets › Adopt Rex")]
                    public void AdoptRex()
                    {
            #line 3 "/specs/pets.feature"
                        Step("createStore() ──▶ Created");
            #line 5 "/specs/pets.feature"
                        Step("vet() == Ok()");
            #line 6 "/specs/pets.feature"
                        Step("adopt(\"Rex\")");
            #line 7 "/specs/pets.feature"
                        Step("Adopted");
            #line default
                    }
                }
            }

            """.ReplaceLineEndings("\n"), new XunitV3Emitter().Emit(new TestClass("Pets.Tests", "Pets", EquatableArray.Of(testCase))));
    }

    [Fact]
    public void An_outline_whose_examples_have_no_rows_is_left_out_and_reported()
    {
        var parsed = ScenarioParser.Parse("""
            Feature: Checkout
              Scenario Outline: Pay
                When charge()
                Then <answer>
                Examples:
                  | answer |
              Scenario: Refund
                When refund()
                Then Ok()
            """, TestContext.Current.CancellationToken);
        Assert.Empty(parsed.Diagnostics);

        var plan = GherkinPlan.Plan(parsed.Claims, "Checkout");

        Assert.Equal(["Refund"], plan.Tests.Select(t => t.MethodName));
        var (location, message) = Assert.Single(plan.Problems);
        Assert.Equal((5, 5), (location.Line, location.Column));
        Assert.Equal("PM0704 the outline has Examples but no rows, so it never runs; add a row under the header, or make it a Scenario", message);
    }

    private static string Show(TestTrait trait) => trait.Name + "=" + trait.Value;

    private static IReadOnlyList<GherkinTest> Plan(string feature)
    {
        var parsed = ScenarioParser.Parse(feature, TestContext.Current.CancellationToken);
        Assert.Empty(parsed.Diagnostics);
        var plan = GherkinPlan.Plan(parsed.Claims, GherkinNames.ClassName(parsed.Claims[0].Origin.Feature!, 1));
        Assert.Empty(plan.Problems);
        return plan.Tests;
    }

    [Fact]
    public void Any_title_names_a_valid_method() =>
        Gen.String.Sample(title => SyntaxFacts.IsValidIdentifier(GherkinNames.MethodName(title, 1)));

    [Fact]
    public void Unique_names_are_distinct_avoid_reserved_ones_and_keep_each_first_name() =>
        Gen.OneOf("Pay", "Pay_2", "Pay_3", "Refund", "Refund_2").List[0, 12].Sample(names =>
        {
            var unique = GherkinNames.Unique(names, "Pay");
            return unique.Count == names.Count
                && unique.Distinct(StringComparer.Ordinal).Count() == unique.Count
                && !unique.Contains("Pay")
                && names.Distinct(StringComparer.Ordinal).Where(name => name != "Pay").All(name => unique[names.IndexOf(name)] == name);
        });
}
