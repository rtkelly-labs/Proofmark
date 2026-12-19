using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A doc claim that names scenario names, end to end: the test project's <c>[ProofmarkWiring]</c> class makes
/// <c>_orders</c> for real, a fake is generated for each unwired collaborator from the claim's exact Givens, a
/// <c>(_payments.Charge not called)</c> note checks the fake's calls, and the test compiles and runs.
/// </summary>
public sealed class WiredClaims
{
    private const string Wiring = """
        using Proofmark.Testing.Wiring;

        namespace Shop.Tests;

        [ProofmarkWiring]
        public partial class OrdersWiring
        {
            public Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory) => new Shop.Orders(payments, inventory);
        }
        """;

    private static string Shop(params string[] claims) => $$"""
        using System.Threading.Tasks;

        namespace Shop;

        public interface IPayments { Task<string> Charge(string card, decimal amount); }

        public interface IInventory { int Stock(string item); int Level { get; } }

        public interface IOrders
        {
            /// <summary>Places an order.</summary>
            /// <code>
        {{string.Join("\n", claims.Select(claim => "    /// " + claim))}}
            /// </code>
            Task<string> Place(string item, string card);
        }

        public sealed class Orders(IPayments payments, IInventory inventory) : IOrders
        {
            public async Task<string> Place(string item, string card)
            {
                if (inventory.Stock(item) == 0)
                {
                    return "out of stock";
                }

                return await payments.Charge(card, 120m) == "declined" ? "payment required" : "placed";
            }
        }
        """;

    [Fact]
    public void An_event_in_a_referenced_interface_points_at_the_claim_that_needs_the_fake()
    {
        const string library = """
            namespace Shop;
            public interface IClock { event System.Action Ticked; int Hour { get; } }
            public interface IOrders { int Place(); }
            """;
        const string wiring = """
            using Proofmark.Testing.Wiring;
            namespace Shop.Tests;
            [ProofmarkWiring]
            public partial class OrdersWiring
            {
                public Shop.IOrders Orders(Shop.IClock clock) => default!;
            }
            """;
        var generated = DocProject.Of(library).GenerateClaims("Shop.IOrders.Place\n    _orders.Place() --> 1    given _clock.Hour == 1\n", DocProject.ClaimsPath, wiring);

        Assert.StartsWith($"PM0814 {DocProject.ClaimsPath}(2,5):", Assert.Single(generated.Diagnostics), StringComparison.Ordinal);
        Assert.Null(Assert.Single(generated.Run.Results).Exception);
    }

    [Fact]
    public async Task A_generic_or_nested_collaborator_is_faked_from_its_symbol()
    {
        const string library = """
            namespace Shop;

            public interface IRepo<T> { T Find(string key); }

            public static class Outer
            {
                public interface IClock { int Hour(); }
            }

            public interface IDesk
            {
                /// <summary>Greets.</summary>
                /// <code>
                /// _desk.Greet("tea") --> 9    given _repo.Find("tea") == 1    given _clock.Hour() == 9
                /// </code>
                int Greet(string key);
            }

            public sealed class Desk(IRepo<int> repo, Outer.IClock clock) : IDesk
            {
                public int Greet(string key) => repo.Find(key) == 1 ? clock.Hour() : 0;
            }
            """;
        const string wiring = """
            using Proofmark.Testing.Wiring;

            namespace Shop.Tests;

            public static class Holder
            {
                [ProofmarkWiring]
                public partial class DeskWiring
                {
                    public Shop.IDesk Desk(Shop.IRepo<int> repo, Shop.Outer.IClock clock) => new Shop.Desk(repo, clock);
                }
            }
            """;

        var generated = DocProject.Of(library).Generate(wiring);

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal([("IDesk_Greet_Claims.Line_14", (string?)null)], outcomes.Select(o => (o.Key, o.Value?.Message)));
    }

    [Fact]
    public async Task A_wired_claim_with_a_generated_fake_passes()
    {
        var generated = DocProject.Of(Shop(
            "_orders.Place(\"tea\", \"card\") ──▶ \"out of stock\"    given _inventory.Stock(\"tea\") == 0    (_payments.Charge not called)",
            "_orders.Place(\"tea\", \"card\") ──▶ \"payment required\"    given _inventory.Stock(\"tea\") == 3    given _payments.Charge(\"card\", 120) == \"declined\"",
            "_orders.Place(\"tea\", \"card\") ──▶ \"out of stock\"    given _inventory.Stock(\"tea\") == 0    given _inventory.Level == 5"))
            .Generate(Wiring);

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(["IOrders_Place_Claims.Line_13", "IOrders_Place_Claims.Line_14", "IOrders_Place_Claims.Line_15"], outcomes.Keys);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Fact]
    public async Task A_wired_claim_that_does_not_hold_fails_with_what_the_fake_saw()
    {
        var generated = DocProject.Of(Shop(
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(\"tea\") == 0",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(\"tea\") == 3    given _payments.Charge(\"card\", 120) == \"ok\"    (_payments.Charge not called)",
            "_orders ── Place(\"mug\", \"card\") ──▶ \"out of stock\"    given _inventory.Stock(\"tea\") == 0"))
            .Generate(Wiring);

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal($"PM0501 {WalkingSkeleton.Printed("_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(\"tea\") == 0")} does not hold: it gave \"out of stock\"", outcomes["IOrders_Place_Claims.Line_13"]!.Message);
        Assert.Equal("PM0502 _payments.Charge was called once, with (\"card\", 120); the claim says it was not called", outcomes["IOrders_Place_Claims.Line_14"]!.Message);
        Assert.Equal("PM0801 _inventory.Stock(\"mug\") has no Given; the conditions cover Stock(\"tea\")", outcomes["IOrders_Place_Claims.Line_15"]!.Message);
    }

    [Fact]
    public void What_the_wiring_cannot_compose_is_a_diagnostic_at_the_claim()
    {
        var generated = DocProject.Of(Shop(
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _clock.Now == 1",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _orders.Place(\"a\", \"b\") == \"x\"",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Count(\"tea\") == 1",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given 1 == 1",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(\"tea\") == 1    given _inventory.Stock(\"tea\") == 2",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(nope) == 1",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(\"tea\") == \"many\"",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Depth == 1",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(\"tea\") > 0",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Level",
            "_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(\"tea\")"))
            .Generate(Wiring);

        Assert.Equal(
            [
                $"PM0813 {DocProject.LibPath}(13,9): _clock is not in OrdersWiring; its names are _orders, _payments and _inventory",
                $"PM0812 {DocProject.LibPath}(14,9): _orders is wired by OrdersWiring.Orders, so a Given can't fake it; remove the Given, or the wiring method so it is faked",
                $"PM0520 {DocProject.LibPath}(15,9): 'Count' is not a member of IInventory that takes 1 argument",
                $"PM0522 {DocProject.LibPath}(16,9): 'given 1 == 1' is not an exact condition on a fake, such as given _inventory.Stock(\"tea\") == 0",
                $"PM0816 {DocProject.LibPath}(17,9): _inventory.Stock(\"tea\") is given twice, as 1 and 2; keep one",
                $"PM0525 {DocProject.LibPath}(18,77): 'nope' is a stand-in, which is not run as a test yet; define it in the block, such as (nope = x => x + 1)",
                $"PM0520 {DocProject.LibPath}(20,9): 'Depth' is not a member of IInventory that takes 0 arguments",
                $"PM0522 {DocProject.LibPath}(21,9): 'given _inventory.Stock(\"tea\") > 0' is not an exact condition on a fake, such as given _inventory.Stock(\"tea\") == 0",
                $"PM0522 {DocProject.LibPath}(22,9): 'given _inventory.Level' is not an exact condition on a fake, such as given _inventory.Stock(\"tea\") == 0",
                $"PM0522 {DocProject.LibPath}(23,9): 'given _inventory.Stock(\"tea\")' is not an exact condition on a fake, such as given _inventory.Stock(\"tea\") == 0",
                $"PM0524 {DocProject.LibPath}(19,9): '{WalkingSkeleton.Printed("_orders.Place(\"tea\", \"card\") ──▶ \"placed\"    given _inventory.Stock(\"tea\") == \"many\"")}' does not compile against IOrders.Place(string, string): Cannot implicitly convert type 'string' to 'int'",
            ],
            generated.Diagnostics);
    }

    [Fact]
    public void A_claims_scenario_names_are_found_wherever_it_uses_them_in_order_of_first_use()
    {
        var line = Proofmark.Claims.ClaimParser.ParseLine(
            "_a, _ ── F(x => _b, [_c], {\"k\": _d}, [1].exists(y, _e)) ──▶ _a    given _f.G() == 1    (_g.H not called)",
            new Proofmark.Expressions.Position(1, 1));

        Assert.Empty(line.Diagnostics);
        Assert.Equal(["_a", "_b", "_c", "_d", "_e", "_f", "_g"], Proofmark.Generator.Binding.ClaimWiring.Names((Proofmark.Claims.Claim)line.Line!));
    }

    [Fact]
    public void Two_wirings_and_a_bad_wiring_class_are_diagnostics()
    {
        const string twice = """
            using Proofmark.Testing.Wiring;

            namespace Shop.Tests;

            [ProofmarkWiring]
            public partial class OrdersWiring { public Shop.IOrders Orders(Shop.IPayments payments, Shop.IInventory inventory) => null!; }

            [ProofmarkWiring]
            public class StockWiring { }
            """;
        var generated = DocProject.Of(Shop("_orders.Place(\"tea\", \"card\") ──▶ \"placed\"")).Generate(twice);

        Assert.Equal(
            [
                "PM0805 /tests/Test0.cs(9,14): StockWiring must be partial, so Proofmark can add to it",
                $"PM0522 {DocProject.LibPath}(13,9): the claim names _orders, and 2 classes are [ProofmarkWiring]; keep one",
            ],
            generated.Diagnostics);
    }
}
