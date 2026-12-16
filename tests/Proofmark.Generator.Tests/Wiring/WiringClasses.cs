using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;
using Xunit;

namespace Proofmark.Generator.Tests.Wiring;

/// <summary>
/// A wired collaborator is real and an unwired one is faked; a wiring class or method that can't be satisfied is a
/// build error on it.
/// </summary>
public sealed class WiringClasses
{
    private const string Shop = """
        using Proofmark.Testing.Wiring;
        namespace Shop;
        public interface IOrders { }
        public interface IPayments { }
        public interface IInventory { }
        public interface IClock { }
        public interface IAudit { }
        """;

    [Fact]
    public void A_method_returning_an_interface_wires_it_and_takes_its_collaborators()
    {
        var wiring = Sources.Wiring(Shop + """
            [ProofmarkWiring]
            public partial class OrdersWiring
            {
                public IOrders Orders(IPayments payments, IInventory inventory) => null!;
                internal static IPayments Payments() => null!;
                public string Describe() => "not wiring";
                public OrdersWiring() { }
            }
            """);

        Assert.Equal("OrdersWiring", wiring.Name);
        Assert.Equal("global::Shop.OrdersWiring", wiring.TypeName);
        Assert.Empty(wiring.Diagnostics);
        Assert.Equal(
            [
                "Orders as _orders: global::Shop.IOrders (IOrders), instance, takes _payments: global::Shop.IPayments (IPayments), _inventory: global::Shop.IInventory (IInventory)",
                "Payments as _payments: global::Shop.IPayments (IPayments), static, takes nothing",
            ],
            wiring.Methods.Select(Describe));
    }

    [Theory]
    [InlineData("public class OrdersWiring { }", "PM0805 OrdersWiring must be partial, so Proofmark can add to it")]
    [InlineData("public static partial class OrdersWiring { }", "PM0806 a scenario can't make OrdersWiring: it is static; a wiring class needs a constructor without parameters")]
    [InlineData("public abstract partial class OrdersWiring { }", "PM0806 a scenario can't make OrdersWiring: it is abstract; a wiring class needs a constructor without parameters")]
    [InlineData("public partial class OrdersWiring<T> { }", "PM0806 a scenario can't make OrdersWiring<T>: it is generic; a wiring class needs a constructor without parameters")]
    [InlineData("public partial class OrdersWiring { private OrdersWiring() { } }", "PM0806 a scenario can't make OrdersWiring: it has no constructor without parameters; a wiring class needs a constructor without parameters")]
    [InlineData("public partial class OrdersWiring { public OrdersWiring(IClock clock) { } }", "PM0806 a scenario can't make OrdersWiring: it has no constructor without parameters; a wiring class needs a constructor without parameters")]
    public void A_wiring_class_must_be_partial_and_constructible(string declaration, string message) =>
        Assert.Equal([message], Sources.Wiring(Shop + "[ProofmarkWiring]\n" + declaration).Diagnostics.Select(diagnostic => diagnostic.ToString()));

    [Theory]
    [InlineData("public IPayments Payments<T>() => null!;", "PM0807 OrdersWiring.Payments can't wire IPayments: it is generic")]
    [InlineData("private IPayments Payments() => null!;", "PM0807 OrdersWiring.Payments can't wire IPayments: a test can't reach it; make it internal or public")]
    [InlineData("protected IPayments Payments() => null!;", "PM0807 OrdersWiring.Payments can't wire IPayments: a test can't reach it; make it internal or public")]
    [InlineData("private protected IPayments Payments() => null!;", "PM0807 OrdersWiring.Payments can't wire IPayments: a test can't reach it; make it internal or public")]
    [InlineData("public IOrders Orders(System.TimeSpan timeout) => null!;", "PM0809 OrdersWiring.Orders takes 'timeout' as a TimeSpan; a wiring method takes interfaces, each wired or faked")]
    [InlineData("public IOrders Orders(Shop.OrdersWiring other) => null!;", "PM0809 OrdersWiring.Orders takes 'other' as an OrdersWiring; a wiring method takes interfaces, each wired or faked")]
    [InlineData("public IOrders Orders(ref IPayments payments) => null!;", "PM0809 OrdersWiring.Orders takes 'payments' by reference; a wiring method takes interfaces, each wired or faked")]
    [InlineData("public IOrders Orders() => null!; public IOrders StubOrders() => null!;", "PM0808 OrdersWiring.Orders and OrdersWiring.StubOrders both wire IOrders; keep one")]
    [InlineData("public IOrders Orders(IPayments store) => null!; public IPayments Payments(IInventory store) => null!;", "PM0811 _store means IPayments in Orders and IInventory in Payments; rename one")]
    [InlineData("public IOrders Orders(IPayments orders) => null!;", "PM0811 _orders means IOrders in Orders and IPayments in Orders; rename one")]
    [InlineData("public IOrders Get() => null!; public IPayments get() => null!;", "PM0811 _get means IOrders in Get and IPayments in get; rename one")]
    [InlineData("public IOrders Get() => null!; public IPayments Get(IClock clock) => null!;", "PM0811 _get means IOrders in Get and IPayments in Get; rename one")]
    public void A_wiring_method_that_cant_be_satisfied_is_a_build_error(string members, string message)
    {
        var wiring = Sources.Wiring(Shop + "[ProofmarkWiring] public partial class OrdersWiring { " + members + " }");

        Assert.Equal([message], wiring.Diagnostics.Select(diagnostic => diagnostic.ToString()));
    }

    [Fact]
    public void A_partial_record_can_wire()
    {
        var wiring = Sources.Wiring(Shop + "[ProofmarkWiring] public partial record OrdersWiring { public IOrders Orders() => null!; }");

        Assert.Empty(wiring.Diagnostics);
        Assert.Equal("_orders", Assert.Single(wiring.Methods).Name);
    }

    [Fact]
    public void A_nullable_interface_is_the_same_collaborator()
    {
        var wiring = Sources.Wiring(Shop + """
            [ProofmarkWiring] public partial class OrdersWiring
            {
                public IOrders Orders(IPayments payments) => null!;
                public IPayments? Payments() => null;
            }
            """);

        var plan = WiringPlan.Resolve(wiring, ["_orders"], [], spot: null);

        Assert.Empty(wiring.Diagnostics);
        Assert.Empty(plan.Diagnostics);
        Assert.Equal(["_payments", "_orders"], plan.Steps.Select(step => step.Name));
    }

    [Fact]
    public void A_refused_method_is_left_out_of_the_wiring()
    {
        var wiring = Sources.Wiring(Shop + """
            [ProofmarkWiring] public partial class OrdersWiring
            {
                public IOrders Orders(System.TimeSpan timeout, IClock clock) => null!;
                private IClock Clock() => null!;
                public IOrders StubOrders() => null!;
                public IAudit Audit() => null!;
            }
            """);

        Assert.Equal(["StubOrders", "Audit"], wiring.Methods.Select(method => method.Method));
    }

    [Theory]
    [InlineData("public IOrders Get() => null!; public IPayments get() => null!;")]
    [InlineData("public IOrders Get() => null!; public IPayments Get(IClock clock) => null!;")]
    [InlineData("public IOrders Get() => null!; public IPayments Payments(IInventory get) => null!;")]
    public void A_method_whose_name_means_a_second_interface_is_left_out_so_planning_never_throws(string members)
    {
        var wiring = Sources.Wiring(Shop + "[ProofmarkWiring] public partial class OrdersWiring { " + members + " }");

        var plan = WiringPlan.Resolve(wiring, ["_get"], [], spot: null);

        Assert.Equal(["Get"], wiring.Methods.Select(method => method.Method));
        Assert.Equal("PM0811", Assert.Single(wiring.Diagnostics).Id);
        Assert.Empty(plan.Diagnostics);
        Assert.Equal("var wiring = new global::Shop.OrdersWiring();\nvar _get = wiring.Get();\n", plan.Emit(wiring, _ => "Fake"), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void Wiring_methods_that_need_each_other_in_a_circle_are_refused()
    {
        var wiring = Sources.Wiring(Shop + """
            [ProofmarkWiring] public partial class OrdersWiring
            {
                public IAudit Audit(IOrders orders) => null!;
                public IOrders Orders(IPayments payments) => null!;
                public IPayments Payments(IOrders orders) => null!;
                public IClock Clock(IClock clock) => null!;
                public IInventory Inventory(IAudit audit) => null!;
            }
            """);

        Assert.Equal(
            [
                "PM0810 OrdersWiring wires in a circle: Orders needs IPayments and Payments needs IOrders; fake one of them by removing its wiring method",
                "PM0810 OrdersWiring wires in a circle: Clock needs IClock; fake one of them by removing its wiring method",
            ],
            wiring.Diagnostics.Select(diagnostic => diagnostic.ToString()));
        Assert.Equal(["Audit", "Inventory"], wiring.Methods.Select(method => method.Method));
    }

    [Fact(Timeout = 30_000)]
    public async Task Collaborators_shared_by_many_methods_are_searched_for_circles_once_each()
    {
        // 40 layers, each two methods taking both of the next layer's: 2^40 paths from the top, and no circle.
        const int Layers = 40;
        var interfaces = Enumerable.Range(0, Layers + 1).Select(layer => $"public interface IA{layer} {{ }} public interface IB{layer} {{ }}");
        var methods = Enumerable.Range(0, Layers).SelectMany(layer => "AB".Select(side =>
            $"public I{side}{layer} {side}{layer}(IA{layer + 1} a{layer + 1}, IB{layer + 1} b{layer + 1}) => null!;"));
        var source = "using Proofmark.Testing.Wiring;\n" + string.Join("\n", interfaces)
            + "\n[ProofmarkWiring] public partial class W {\n" + string.Join("\n", methods) + "\n}\n";

        await Task.Yield();
        var wiring = WiringAnalysis.Analyze(Sources.WiringClass(Sources.Compile(source)), TestContext.Current.CancellationToken);

        Assert.Empty(wiring.Diagnostics);
        Assert.Equal(2 * Layers, wiring.Methods.Count);
    }

    [Fact]
    public void A_diagnostic_points_at_what_it_is_about()
    {
        const string Source = Shop + """
            [ProofmarkWiring] public partial class OrdersWiring
            {
                public IOrders Orders(System.TimeSpan timeout) => null!;
            }
            """;

        var diagnostic = Assert.Single(Sources.Wiring(Source).Diagnostics).ToDiagnostic();

        Assert.Equal(
            "Source0.cs(9,20): error PM0809: OrdersWiring.Orders takes 'timeout' as a TimeSpan; a wiring method takes interfaces, each wired or faked",
            diagnostic.ToString());
        Assert.Equal(
            (new TextSpan(Source.IndexOf("Orders(", StringComparison.Ordinal), "Orders".Length), new LinePositionSpan(new(8, 19), new(8, 25))),
            (diagnostic.Location.SourceSpan, diagnostic.Location.GetLineSpan().Span));
    }

    [Fact]
    public void A_diagnostic_about_a_scenario_points_at_where_it_starts()
    {
        var diagnostic = new WiringDiagnostic("PM0813", "_x is not in W; it wires nothing", SourceRange.At(new SourceSpot("Orders.feature", 3, 5))).ToDiagnostic();

        Assert.Equal("Orders.feature(3,5): error PM0813: _x is not in W; it wires nothing", diagnostic.ToString());
    }

    [Fact]
    public void A_symbol_with_no_source_has_no_place() =>
        Assert.Null(Spots.Of(Sources.Compile("class C { }").GetSpecialType(Microsoft.CodeAnalysis.SpecialType.System_String)));

    [Fact]
    public void Analysis_stops_when_the_build_is_cancelled()
    {
        var type = Sources.WiringClass(Sources.Compile(Shop + "[ProofmarkWiring] public partial class OrdersWiring { public IOrders Orders() => null!; }"));

        _ = Assert.Throws<OperationCanceledException>(() => WiringAnalysis.Analyze(type, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void The_same_class_gives_an_equal_model_so_the_generator_can_cache_it()
    {
        const string Source = Shop + "[ProofmarkWiring] public partial class OrdersWiring { public IOrders Orders(IPayments payments) => null!; }";

        var first = Sources.Wiring(Source);
        var second = Sources.Wiring(Source);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, Sources.Wiring(Source.Replace("payments", "pay", StringComparison.Ordinal)));
    }

    [Fact]
    public void Every_code_in_the_catalogue_is_an_error_with_its_own_descriptor()
    {
        Assert.Equal(12, WiringDiagnostics.Ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(WiringDiagnostics.Ids, id =>
        {
            Assert.Equal(id, WiringDiagnostics.Descriptor(id).Id);
            Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, WiringDiagnostics.Descriptor(id).DefaultSeverity);
        });
        Assert.Equal(
            "error PM0813: _x is not in W; it wires nothing",
            new WiringDiagnostic("PM0813", "_x is not in W; it wires nothing", null).ToDiagnostic().ToString());
    }

    private static string Describe(WiringMethod method) =>
        $"{method.Method} as {method.Name}: {method.Service} ({method.ServiceDisplay}), {(method.IsStatic ? "static" : "instance")}, takes "
        + (method.Parameters.Count == 0
            ? "nothing"
            : string.Join(", ", method.Parameters.Select(parameter => $"{parameter.Name}: {parameter.Service} ({parameter.ServiceDisplay})")));
}
