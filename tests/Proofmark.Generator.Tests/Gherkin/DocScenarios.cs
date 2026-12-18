using Proofmark.Expressions;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Emit;
using Proofmark.Generator.Gherkin;
using Proofmark.Generator.Model;
using Proofmark.Scenarios;
using Proofmark.Scenarios.Gherkin;
using Xunit;

namespace Proofmark.Generator.Tests.Gherkin;

/// <summary>
/// Gherkin in a doc comment binds to the documented member: the block is a feature named after the member unless it
/// names its own, and every step points back at the doc line and column it was written on.
/// </summary>
public sealed class DocScenarios
{
    private const string Orders = """
        namespace Shop
        {
            public sealed class Orders
            {
                /// <summary>Places an order.</summary>
                /// <remarks>
                /// <code lang="gherkin">
                /// @checkout
                /// Scenario: A declined card
                ///   Given _payments.Charge(card, amount) == Err(Declined)
                ///   When cart.total &gt; 0 ── Place(cart, card)
                ///   Then Err(402)
                /// </code>
                /// </remarks>
                public int Place(int cart, int card) => 0;
            }
        }
        """;

    private const string OwnFeature = """
        public sealed class Orders
        {
            /// <code lang="gherkin">
            /// Feature: Checkout
            ///   Scenario: Pay
            ///     When Place(1, 2)
            ///     Then 0
            /// </code>
            public int Place(int cart, int card) => 0;
        }
        """;

    [Fact]
    public void A_block_is_a_feature_named_after_its_member()
    {
        var (_, plan) = Read(Orders);

        var test = Assert.Single(plan);
        Assert.Equal(("ADeclinedCard", "Place › A declined card"), (test.MethodName, test.DisplayName));
        Assert.Equal(["Category=checkout"], test.Traits.Select(t => t.Name + "=" + t.Value));
    }

    [Fact]
    public void A_block_that_names_its_feature_keeps_it()
    {
        var (_, plan) = Read(OwnFeature);

        Assert.Equal("Checkout › Pay", Assert.Single(plan).DisplayName);
    }

    [Fact]
    public void Each_step_points_at_its_doc_line_and_column_past_decoded_entities()
    {
        var (scenarios, plan) = Read(Orders);
        var claim = Assert.Single(plan).Claim;

        Assert.Equal(new SourceSpot("/src/File0.cs", 10, 21), scenarios.Spot(claim.Given[0].Text.Position));
        Assert.Equal(new SourceSpot("/src/File0.cs", 11, 20), scenarios.Spot(claim.When.Inputs[0].Value.Position));
        Assert.Equal(new SourceSpot("/src/File0.cs", 11, 41), scenarios.Spot(claim.When.Operation.Position));
    }

    [Fact]
    public void A_doc_blocks_test_case_puts_each_step_at_its_doc_line()
    {
        var (scenarios, plan) = Read(Orders);

        var testCase = GherkinCases.Case(Assert.Single(plan), scenarios.Spot, step => step.Text, EquatableArray<TestParameter>.Empty, _ => EquatableArray<string>.Empty);

        Assert.Equal(
            [
                new TestStatement("_payments.Charge(card, amount) == Err(Declined)", new SourceSpot("/src/File0.cs", 10, 21)),
                new TestStatement("Place(cart, card)", new SourceSpot("/src/File0.cs", 11, 41)),
                new TestStatement("Err(402)", new SourceSpot("/src/File0.cs", 12, 20)),
            ],
            testCase.Body);
        Assert.Equal(new SourceSpot("/src/File0.cs", 9, 13), testCase.Spot);
    }

    [Fact]
    public void The_added_feature_line_points_at_the_block_or_else_the_member()
    {
        var (scenarios, _) = Read(Orders);
        var member = Assert.Single(Driver.Members(Orders));
        var empty = DocGherkin.Read(member, new DocBlock("gherkin", EquatableArray<DocLine>.Empty));

        Assert.Equal(new SourceSpot("/src/File0.cs", 8, 13), scenarios.Spot(new Position(1, 1)));
        Assert.Equal(member.Spot, empty.Spot(new Position(1, 1)));
        Assert.Equal("Feature: Place", empty.Text);
    }

    [Fact]
    public void An_unfinished_block_reports_on_its_own_lines()
    {
        const string Unfinished = """"
            public sealed class Orders
            {
                /// <code lang="gherkin">
                /// Scenario: Pay
                ///   Given load() ──▶ Ok()
                ///     """
                ///     never closed
                /// </code>
                public int Place(int cart, int card) => 0;
            }
            """";
        var member = Assert.Single(Driver.Members(Unfinished));
        var scenarios = DocGherkin.Read(member, Assert.Single(member.Blocks));
        var parsed = GherkinParser.Parse(scenarios.Text, TestContext.Current.CancellationToken);

        Assert.Equal("Place", parsed.Document.Feature?.Name);
        var diagnostic = Assert.Single(parsed.Diagnostics);
        Assert.Equal("PM0611", diagnostic.Code);
        Assert.Equal(new SourceSpot("/src/File0.cs", 7, 25), scenarios.Spot(diagnostic.Position));
        Assert.Equal(new SourceSpot("/src/File0.cs", 7, 13), scenarios.Spot(new Position(99, 1)));
    }

    private static (DocGherkin Scenarios, IReadOnlyList<GherkinTest> Plan) Read(string source)
    {
        var member = Assert.Single(Driver.Members(source));
        var scenarios = DocGherkin.Read(member, Assert.Single(member.Blocks, b => b.Lang == "gherkin"));
        var parsed = ScenarioParser.Parse(scenarios.Text, TestContext.Current.CancellationToken);
        Assert.Empty(parsed.Diagnostics);
        var plan = GherkinPlan.Plan(parsed.Claims, GherkinNames.ClassName(member.Name, 1));
        Assert.Empty(plan.Problems);
        return (scenarios, plan.Tests);
    }
}
