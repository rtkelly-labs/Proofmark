namespace Proofmark.Testing.Wiring;

/// <summary>
/// Marks a partial class that says what each name in a scenario is. A method that returns an interface wires it for
/// real; its parameters are the collaborators, each wired by another method or faked from the scenario's exact
/// <c>Given</c> conditions.
/// </summary>
/// <remarks>
/// Names come from the class: a method <c>Orders</c> is <c>_orders</c>, and a parameter <c>inventory</c> is
/// <c>_inventory</c>.
/// <code>
/// [ProofmarkWiring] partial class OrdersWiring { IOrders Orders(IPayments payments) => new Orders(payments); }
///   ──▶ _orders is real; _payments is a fake built from the Givens
/// </code>
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ProofmarkWiringAttribute : Attribute;
