using System.Runtime.Loader;
using Proofmark.Generator.Fakes;
using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;
using Proofmark.Testing;
using Proofmark.Testing.Fakes;
using Xunit;

namespace Proofmark.Generator.Tests.Wiring;

/// <summary>
/// The Direction Review's service: <c>_orders</c> is wired for real, and <c>_payments</c> and <c>_inventory</c> are
/// fakes built from each scenario's exact conditions. Each scenario is composed and its fakes generated as the
/// generator does it, then compiled and run.
/// </summary>
/// <remarks>
/// The scenario bodies (the <c>When</c> and <c>Then</c>) are written by hand here; emitting them is the Gherkin
/// generator's part.
/// </remarks>
public sealed class ServiceScenarios
{
    private const string Shop = """
        using System.Threading.Tasks;
        using Proofmark.Testing.Wiring;
        namespace Shop;

        public interface IPayments { Task<string> Charge(string card, decimal amount); }
        public interface IInventory { int Stock(string item); }
        public interface IOrders { Task<string> Place(string item, string card); }

        public sealed class Orders(IPayments payments, IInventory inventory) : IOrders
        {
            public async Task<string> Place(string item, string card)
            {
                int stock;
                try
                {
                    stock = inventory.Stock(item);
                }
                catch (System.Exception) when (item == "careless")
                {
                    stock = 0;
                }

                if (stock == 0)
                {
                    return "out of stock";
                }

                return await payments.Charge(card, 120m) == "declined" ? "payment required" : "placed";
            }
        }

        [ProofmarkWiring]
        public partial class OrdersWiring
        {
            public IOrders Orders(IPayments payments, IInventory inventory) => new Orders(payments, inventory);
        }
        """;

    [Fact]
    public async Task Out_of_stock_never_charges()
    {
        // Given _inventory.Stock("tea") == 0
        // When  _orders.Place("tea", "card") ──▶ "out of stock"
        // Then  _payments.Charge not called
        var outcome = await Run(
            """
            var placed = await _orders.Place("tea", "card");
            _payments.Calls.NotCalled("Charge");
            """,
            ("_inventory", "Stock", "0", ["\"tea\""]));

        Assert.Equal("out of stock", outcome);
    }

    [Fact]
    public async Task A_declined_payment_is_payment_required()
    {
        // cart, card ── _orders.Place("tea", "card") ──▶ "payment required"
        //   given _inventory.Stock("tea") == 3 and _payments.Charge("card", 120) == "declined"
        var outcome = await Run(
            """var placed = await _orders.Place("tea", "card");""",
            ("_inventory", "Stock", "3", ["\"tea\""]),
            ("_payments", "Charge", "\"declined\"", ["\"card\"", "120m"]));

        Assert.Equal("payment required", outcome);
    }

    [Fact]
    public async Task A_call_no_Given_covers_fails_the_scenario()
    {
        var failure = await Assert.ThrowsAsync<ClaimFailedException>(() => Run(
            """var placed = await _orders.Place("mug", "card");""",
            ("_inventory", "Stock", "3", ["\"tea\""])));

        Assert.Equal("PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")", failure.Message);
    }

    [Fact]
    public async Task An_uncovered_call_the_service_swallows_still_fails_the_scenario()
    {
        // Orders catches the fake's failure for "careless" and carries on; the scenario's last check still fails.
        var failure = await Assert.ThrowsAsync<ClaimFailedException>(() => Run(
            """var placed = await _orders.Place("careless", "card");""",
            ("_inventory", "Stock", "3", ["\"tea\""])));

        Assert.Equal("PM0801 _inventory.Stock(\"careless\") has no Given; the conditions cover Stock(\"tea\")", failure.Message);
    }

    [Fact]
    public async Task A_charge_the_scenario_says_never_happens_fails_with_the_call()
    {
        var failure = await Assert.ThrowsAsync<ClaimFailedException>(() => Run(
            """
            var placed = await _orders.Place("tea", "card");
            _payments.Calls.NotCalled("Charge");
            """,
            ("_inventory", "Stock", "3", ["\"tea\""]),
            ("_payments", "Charge", "\"ok\"", ["\"card\"", "120m"])));

        Assert.Equal(
            "PM0502 _payments.Charge was called once, with (\"card\", 120); the claim says it was not called",
            failure.Message);
    }

    [Fact]
    public async Task A_collaborator_the_scenario_never_names_is_faked()
    {
        // Given _inventory.Stock("tea") == 0
        // When  _orders.Place("tea", "card") ──▶ "out of stock"
        var outcome = await Run("""var placed = await _orders.Place("tea", "card");""", ("_inventory", "Stock", "0", ["\"tea\""]));

        Assert.Equal("out of stock", outcome);
    }

    [Fact]
    public async Task A_call_to_a_collaborator_the_scenario_never_names_fails_the_scenario()
    {
        var failure = await Assert.ThrowsAsync<ClaimFailedException>(() => Run(
            """var placed = await _orders.Place("tea", "card");""",
            ("_inventory", "Stock", "3", ["\"tea\""])));

        Assert.Equal("PM0801 _payments.Charge(\"card\", 120) has no Given, and no Given names _payments", failure.Message);
    }

    /// <summary>
    /// Composes the scenario from the wiring, generates a fake per faked name from its conditions, compiles it all
    /// with warnings as errors, and runs the body.
    /// </summary>
    private static async Task<string> Run(string body, params (string Name, string Member, string Value, string[] Arguments)[] givens)
    {
        var compilation = Sources.Compile(Shop);
        var wiring = WiringAnalysis.Analyze(Sources.WiringClass(compilation), TestContext.Current.CancellationToken);
        var named = givens.Select(given => given.Name).Concat(body.Contains("_payments", StringComparison.Ordinal) ? ["_payments"] : []).Distinct().ToList();
        var plan = WiringPlan.Resolve(wiring, ["_orders", .. named], [.. givens.Select(given => given.Name).Distinct()], spot: null);
        Assert.Empty(wiring.Diagnostics);
        Assert.Empty(plan.Diagnostics);

        var fakes = plan.Steps.Where(step => step.Method is null).Select(step =>
        {
            var shape = FakeShape.Read(compilation.GetTypeByMetadataName(step.Service["global::".Length..])!, step.Name, TestContext.Current.CancellationToken);
            var answers = givens.Where(given => given.Name == step.Name).Select(given => new FakeAnswer(
                shape.Members.Single(member => member.Name == given.Member),
                EquatableArray.From(given.Arguments),
                given.Value,
                $"{given.Member}({string.Join(", ", given.Arguments)})",
                given.Value,
                null));
            var output = FakeEmitter.Emit(new FakeSpec("Shop.Tests", FakeClass(step.Name), step.Name, shape, EquatableArray.From(answers)));
            Assert.Empty(output.Diagnostics);
            return output.Source!;
        });
        var scenario = $$"""
            namespace Shop.Tests;
            public static class Scenario
            {
                public static async System.Threading.Tasks.Task<string> Run()
                {
            {{plan.Emit(wiring, name => FakeClass(name))}}
            {{body}}
            {{plan.EmitVerify()}}
            return placed;
                }
            }
            """;

        var program = Sources.Compile([Shop, scenario, .. fakes]);
        using var image = new MemoryStream();
        var result = program.Emit(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        image.Position = 0;
        var run = AssemblyLoadContext.Default.LoadFromStream(image).GetType("Shop.Tests.Scenario")!.GetMethod("Run")!;
        return await (Task<string>)run.Invoke(null, null)!;
    }

    private static string FakeClass(string name) => "Fake" + name.TrimStart('_');
}
