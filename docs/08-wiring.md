# Wiring

A claim on a service names it with `_`, and the test project's one `[ProofmarkWiring]` class makes it: each method makes
the interface it returns, and its parameters' names are the claim's names. A collaborator no method makes is faked from
the claim's `given`s.

| Method | Name in a claim | Made by |
|---|---|---|
| `Orders(IPayments payments, IInventory inventory)` | `_orders` | the wiring |
| its parameter `payments` | `_payments` | a fake |
| its parameter `inventory` | `_inventory` | a fake |

```csharp
namespace Shop;

public interface IPayments
{
    string Charge(string card, decimal amount);
}

public interface IInventory
{
    int Stock(string item);

    void Ping();
}

public interface IOrders
{
    string Place(string item, string card);
}

public sealed class Orders(IPayments payments, IInventory inventory) : IOrders
{
    public string Place(string item, string card) =>
        inventory.Stock(item) == 0 ? "out of stock"
        : payments.Charge(card, 120m) == "declined" ? "payment required"
        : "placed";
}
```

```csharp
using Proofmark.Testing.Wiring;
using Shop;

namespace Shop.Tests;

[ProofmarkWiring]
public partial class OrdersWiring
{
    public IOrders Orders(IPayments payments, IInventory inventory) => new Orders(payments, inventory);
}
```

## Wired claims

A `given` after four spaces says what a fake returns for exactly those arguments; a note checks a fake was not called:

```claims
M:Shop.IOrders.Place(System.String,System.String)
    _orders.Place("tea", "card") --> "out of stock"    given _inventory.Stock("tea") == 0
    _orders -- Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == 3    given _payments.Charge("card", 120) == "ok"
    _orders.Place("tea", "card") --> "out of stock"    given _inventory.Stock("tea") == 0    (_payments.Charge not called)
```

A wrong outcome, a call a note forbids, and a call no `given` covers each fail the test:

```claims fails
M:Shop.IOrders.Place(System.String,System.String)
    _orders.Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == 0
    _orders.Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == 3    given _payments.Charge("card", 120) == "ok"    (_payments.Charge not called)
    _orders.Place("mug", "card") --> "out of stock"    given _inventory.Stock("tea") == 0
```

```text
PM0501 _orders.Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == 0 does not hold: it gave "out of stock"
PM0502 _payments.Charge was called once, with ("card", 120); the claim says it was not called
PM0801 _inventory.Stock("mug") has no Given; the conditions cover Stock("tea")
```

## Givens

A name must be one the wiring knows:

```claims refuses PM0813
M:Shop.IOrders.Place(System.String,System.String)
    _shop.Place("tea", "card") --> "placed"
```

```text
PM0813 _shop is not in OrdersWiring; its names are _orders, _payments and _inventory
```

A wired service is real, so it takes no `given`:

```claims refuses PM0812
M:Shop.IOrders.Place(System.String,System.String)
    _orders.Place("tea", "card") --> "placed"    given _orders.Place("tea", "card") == "x"
```

```text
PM0812 _orders is wired by OrdersWiring.Orders, so a Given can't fake it; remove the Given, or the wiring method so it is faked
```

A `given` gives a value, so its call returns one:

```claims refuses PM0815
M:Shop.IOrders.Place(System.String,System.String)
    _orders.Place("tea", "card") --> "placed"    given _inventory.Ping() == 1
```

```text
PM0815 _inventory.Ping() returns nothing, so a Given can't give it a value
```

A call is given once:

```claims refuses PM0816
M:Shop.IOrders.Place(System.String,System.String)
    _orders.Place("tea", "card") --> "placed"    given _inventory.Stock("tea") == 0    given _inventory.Stock("tea") == 5
```

```text
PM0816 _inventory.Stock("tea") is given twice, as 0 and 5; keep one
```

## Wiring classes

A wiring class is partial:

```csharp refuses PM0805
using Proofmark.Testing.Wiring;
using Shop;

namespace Shop.Tests;

[ProofmarkWiring]
// PM0805
public class OrdersWiring
{
    public IOrders Orders(IPayments payments, IInventory inventory) => new Orders(payments, inventory);
}
```

```text
PM0805 OrdersWiring must be partial, so Proofmark can add to it
```

A test can make it:

```csharp refuses PM0806
using Proofmark.Testing.Wiring;
using Shop;

namespace Shop.Tests;

[ProofmarkWiring]
// PM0806
public static partial class OrdersWiring
{
    public static IOrders Orders(IPayments payments, IInventory inventory) => new Orders(payments, inventory);
}
```

```text
PM0806 a scenario can't make OrdersWiring: it is static; a wiring class needs a constructor without parameters
```

Its methods are reachable:

```csharp refuses PM0807
using Proofmark.Testing.Wiring;
using Shop;

namespace Shop.Tests;

[ProofmarkWiring]
public partial class OrdersWiring
{
    // PM0807
    private IOrders Orders(IPayments payments, IInventory inventory) => new Orders(payments, inventory);
}
```

```text
PM0807 OrdersWiring.Orders can't wire IOrders: a test can't reach it; make it internal or public
```

One method makes each interface:

```csharp refuses PM0808
using Proofmark.Testing.Wiring;
using Shop;

namespace Shop.Tests;

[ProofmarkWiring]
public partial class OrdersWiring
{
    public IOrders Orders(IPayments payments, IInventory inventory) => new Orders(payments, inventory);

    // PM0808
    public IOrders StubOrders(IPayments payments, IInventory inventory) => new Orders(payments, inventory);
}
```

```text
PM0808 OrdersWiring.Orders and OrdersWiring.StubOrders both wire IOrders; keep one
```

A method takes interfaces:

```csharp refuses PM0809
using Proofmark.Testing.Wiring;
using Shop;

namespace Shop.Tests;

[ProofmarkWiring]
public partial class OrdersWiring
{
    // PM0809
    public IOrders Orders(IPayments payments, int retries) => new Orders(payments, null!);
}
```

```text
PM0809 OrdersWiring.Orders takes 'retries' as an int; a wiring method takes interfaces, each wired or faked
```

Methods don't need each other in a circle:

```csharp refuses PM0810
using Proofmark.Testing.Wiring;
using Shop;

namespace Shop.Tests;

[ProofmarkWiring]
public partial class OrdersWiring
{
    // PM0810
    public IOrders Orders(IPayments payments, IInventory inventory) => new Orders(payments, inventory);

    public IPayments Payments(IOrders orders) => null!;
}
```

```text
PM0810 OrdersWiring wires in a circle: Orders needs IPayments and Payments needs IOrders; fake one of them by removing its wiring method
```

A parameter name means one interface:

```csharp refuses PM0811
using Proofmark.Testing.Wiring;
using Shop;

namespace Shop.Tests;

[ProofmarkWiring]
public partial class OrdersWiring
{
    public IOrders Orders(IPayments store, IInventory inventory) => new Orders(store, inventory);

    // PM0811
    public IPayments Payments(IInventory store) => null!;
}
```

```text
PM0811 _store means IPayments in Orders and IInventory in Payments; rename one
```
