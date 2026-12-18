using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;
using Xunit;

namespace Proofmark.Generator.Tests.Wiring;

/// <summary>
/// A scenario is composed from its wiring: the names it mentions that the wiring leaves out become fakes, and the
/// wiring methods it needs run after what they take.
/// </summary>
public sealed class Composition
{
    private const string Shop = """
        using Proofmark.Testing.Wiring;
        namespace Shop;
        public interface IOrders { }
        public interface IPayments { }
        public interface IInventory { }
        public interface IClock { }
        public interface IAudit { }
        [ProofmarkWiring]
        public partial class OrdersWiring
        {
            public IOrders Orders(IPayments payments, IInventory inventory, IAudit audit) => null!;
            public IPayments Payments(IAudit audit) => null!;
            public static IAudit Audit() => null!;
            public IClock Clock(IAudit audit, IInventory stock) => null!;
        }
        """;

    private static readonly WiringModel Orders = Sources.Wiring(Shop);

    [Fact]
    public void A_wired_collaborator_is_real_and_an_unwired_one_is_faked()
    {
        var plan = WiringPlan.Resolve(Orders, ["_orders", "_inventory"], ["_inventory"], spot: null);

        Assert.Empty(plan.Diagnostics);
        Assert.Equal(
            """
            var wiring = new global::Shop.OrdersWiring();
            var _inventory = new InventoryFake();
            var _audit = global::Shop.OrdersWiring.Audit();
            var _payments = wiring.Payments(_audit);
            var _orders = wiring.Orders(_payments, _inventory, _audit);

            """,
            plan.Emit(Orders, name => "InventoryFake"),
            ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void A_model_that_names_a_method_or_service_twice_plans_with_the_first_without_throwing()
    {
        var first = Orders.Methods.Single(method => method.Name == "_audit");
        var twice = Orders with
        {
            Methods = EquatableArray.Of(first, first with { Method = "OtherAudit" }, first with { Name = "_other" }),
        };

        var plan = WiringPlan.Resolve(twice, ["_audit", "_other"], [], spot: null);

        Assert.Empty(plan.Diagnostics);
        Assert.Equal(
            "var _audit = global::Shop.OrdersWiring.Audit();\nvar _other = global::Shop.OrdersWiring.Audit();\n",
            plan.Emit(twice, _ => "Fake"),
            ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void A_scenario_ends_by_verifying_each_fake()
    {
        var plan = WiringPlan.Resolve(Orders, ["_clock", "_stock", "_inventory"], ["_stock"], spot: null);

        Assert.Equal("_stock.Calls.Verify();\n_inventory.Calls.Verify();\n", plan.EmitVerify(), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void A_scenario_that_needs_only_static_wiring_makes_no_wiring_object()
    {
        var plan = WiringPlan.Resolve(Orders, ["_audit", "_audit"], [], spot: null);

        Assert.Equal("var _audit = global::Shop.OrdersWiring.Audit();\n", plan.Emit(Orders, name => "unused"), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void A_fake_is_named_by_the_parameter_that_takes_it()
    {
        var plan = WiringPlan.Resolve(Orders, ["_clock", "_stock"], ["_stock"], spot: null);

        Assert.Equal(
            ["_stock: fake global::Shop.IInventory", "_audit: Audit()", "_clock: Clock(_audit, _stock)"],
            plan.Steps.Select(step => $"{step.Name}: " + (step.Method is null ? "fake " + step.Service : $"{step.Method}({string.Join(", ", step.Arguments)})")));
    }

    [Fact]
    public void An_unwired_collaborator_nobody_names_is_faked_and_verified()
    {
        var plan = WiringPlan.Resolve(Orders, ["_orders"], [], spot: null);

        Assert.Empty(plan.Diagnostics);
        Assert.Equal(
            """
            var wiring = new global::Shop.OrdersWiring();
            var _audit = global::Shop.OrdersWiring.Audit();
            var _payments = wiring.Payments(_audit);
            var _inventory = new InventoryFake();
            var _orders = wiring.Orders(_payments, _inventory, _audit);

            """,
            plan.Emit(Orders, name => "InventoryFake"),
            ignoreLineEndingDifferences: true);
        Assert.Equal("_inventory.Calls.Verify();\n", plan.EmitVerify(), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void A_scenario_diagnostic_points_at_the_scenario_when_it_has_a_place()
    {
        var spot = new SourceSpot("Orders.feature", 4, 5);

        var plan = WiringPlan.Resolve(Orders, ["_nothing"], [], spot);

        Assert.Equal(SourceRange.At(spot), Assert.Single(plan.Diagnostics).Spot);
    }

    [Fact]
    public void A_Given_cant_fake_a_wired_collaborator()
    {
        var plan = WiringPlan.Resolve(Orders, ["_payments"], ["_payments"], spot: null);

        Assert.Equal(
            ["PM0812 _payments is wired by OrdersWiring.Payments, so a Given can't fake it; remove the Given, or the wiring method so it is faked"],
            plan.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [Fact]
    public void A_name_the_wiring_doesnt_know_is_a_build_error()
    {
        var plan = WiringPlan.Resolve(Orders, ["_shipping"], [], spot: null);
        var empty = Sources.Wiring("using Proofmark.Testing.Wiring; [ProofmarkWiring] partial class EmptyWiring { }");

        Assert.Equal(
            ["PM0813 _shipping is not in OrdersWiring; its names are _orders, _payments, _audit, _clock, _inventory and _stock"],
            plan.Diagnostics.Select(diagnostic => diagnostic.ToString()));
        Assert.Equal(
            ["PM0813 _orders is not in EmptyWiring; it wires nothing"],
            WiringPlan.Resolve(empty, ["_orders"], [], spot: null).Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [Fact]
    public void Long_name_lists_are_bounded()
    {
        var many = Sources.Wiring("using Proofmark.Testing.Wiring; [ProofmarkWiring] partial class ManyWiring { "
            + string.Join(" ", Enumerable.Range(1, 12).Select(index => $"public IA{index} A{index}() => null!;")) + " "
            + string.Join(" ", Enumerable.Range(1, 12).Select(index => $"public interface IA{index} {{ }}")) + " }");

        var plan = WiringPlan.Resolve(many, ["_b"], [], spot: null);

        Assert.Equal(
            ["PM0813 _b is not in ManyWiring; its names are _a1, _a2, _a3, _a4, _a5, _a6, _a7, _a8, _a9, _a10 and 2 more"],
            plan.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }
}
