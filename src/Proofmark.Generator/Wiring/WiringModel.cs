using Proofmark.Generator.Model;

namespace Proofmark.Generator.Wiring;

/// <summary>
/// What a <c>[ProofmarkWiring]</c> class says, as values: the methods that wire an interface for real, and the
/// diagnostics found on the class.
/// </summary>
/// <param name="Name">The class as a reader sees it: <c>OrdersWiring</c>.</param>
/// <param name="TypeName">The class as generated code names it: <c>global::Shop.OrdersWiring</c>.</param>
/// <param name="Methods">The usable wiring methods, in declaration order.</param>
/// <param name="Diagnostics">What is wrong with the class, whatever scenario uses it.</param>
internal sealed record WiringModel(
    string Name,
    string TypeName,
    EquatableArray<WiringMethod> Methods,
    EquatableArray<WiringDiagnostic> Diagnostics);

/// <summary>
/// A method that wires an interface: <c>IOrders Orders(IPayments payments)</c> ──▶ <c>_orders</c>, needing
/// <c>_payments</c>.
/// </summary>
internal sealed record WiringMethod(
    string Method,
    string Name,
    string Service,
    string ServiceDisplay,
    bool IsStatic,
    EquatableArray<WiringParameter> Parameters,
    SourceRange? Spot);

/// <summary>A collaborator a wiring method takes: <c>IPayments payments</c> ──▶ <c>_payments</c>.</summary>
internal sealed record WiringParameter(string Name, string Service, string ServiceDisplay);
