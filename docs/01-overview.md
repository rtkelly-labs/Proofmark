# Overview

Proofmark turns one-line claims about a .NET library into tests: each claim below runs as an xUnit test against the
[library](#the-library) at the end of the page.


## At a glance

Inputs, the call, and what it gives ([Claims](./03-claims.md)); in a `.claims` file each block starts with its member's
ID, and in a doc comment the claim stands alone in `<code>`:

```claims
M:Shop.Cart.Total(System.Int32[])
    [1, 2, 3] -- Total() --> 6
    Total([1, 2]) --> 3
```

A definition and a lambda ([Claims](./03-claims.md#definitions)):

```claims
M:Shop.Cart.Apply(System.Int32,System.Func{System.Int32,System.Int32})
    (two = 2)
    two -- Apply(x => x + 1) --> 3
```

An exception ([Outcomes](./06-outcomes.md#throws)):

```claims
M:Shop.Cart.Cheapest(System.Int32[])
    [] -- Cheapest() --> throws EmptyCart
```

Lists, maps and holes ([Outcomes](./06-outcomes.md#holes)):

```claims
M:Shop.Cart.Split(System.String)
    "a,b" -- Split() --> ["a", "b"]
    "a,b" -- Split() --> [_, "b"]

M:Shop.Cart.Tally(System.String)
    "a b a" -- Tally() --> {"a": 2, "b": 1}
```

Stand-ins checked for their calls ([Outcomes](./06-outcomes.md#stand-ins)):

```claims
M:Shop.Cart.Each(System.Int32[],System.Action{System.Int32})
    [1] -- Each(f) --> f(1) runs
    [] -- Each(f) --> runs    (f not called)
```

Methods and conversions of a value ([Binding](./07-binding.md)):

```claims
M:Shop.Money.Twice
    Money(2.5) -- Twice() --> Money(5)

M:Shop.Money.op_Implicit(System.Decimal)~Shop.Money
    2.5 --> Money(2.5)
```

A claim that does not hold fails its test:

```claims fails
M:Shop.Cart.Total(System.Int32[])
    [1, 2] -- Total() --> 4
```

```text
PM0501 [1, 2] -- Total() --> 4 does not hold: it gave 3
```

A claim that names nothing the library defines does not build ([Names](./05-names.md)):

```claims refuses PM0520
M:Shop.Cart.Total(System.Int32[])
    [1, 2] -- Total() --> Sum(3)
```

```text
PM0520 'Sum' is not a definition, a lambda parameter, Cart.Total(int[]) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
```

## Packages

| Package | Install it to |
|---|---|
| `Proofmark.Testing` | run claims as tests, in a test project ([Getting started](./02-getting-started.md)) |
| `Proofmark.Cel` | parse, check and evaluate strict CEL |
| `Proofmark.Scenarios` | read claim lines and Gherkin into claims |
| `Proofmark.Hosting` | read claims from another file format |

## Pages

| To | Read |
|---|---|
| set up a test project | [Getting started](./02-getting-started.md) |
| write a claim line | [Claims](./03-claims.md) |
| keep claims beside the code | [Claims files](./04-claims-files.md) |
| know what a name means | [Names](./05-names.md) |
| claim what a call gives | [Outcomes](./06-outcomes.md) |
| know which member runs | [Binding](./07-binding.md) |
| claim on a service and its collaborators | [Wiring](./08-wiring.md) |
| run CEL without claims | [Strict CEL](./10-cel.md) |
| write CEL in a claim | [Expressions](./11-expressions.md) |
| look up a code | [Errors](./12-errors.md) |
| see what is defended | [Security](./16-security.md) |

## The library

```csharp
using System.Linq;

namespace Shop;

public sealed record Money(decimal Amount)
{
    public Money Twice() => new(Amount * 2);

    public static implicit operator Money(decimal amount) => new(amount);
}

public sealed class EmptyCart() : System.Exception("the cart is empty");

public static class Cart
{
    public static int Total(int[] prices) => prices.Sum();

    public static int Cheapest(int[] prices) => prices.Length == 0 ? throw new EmptyCart() : prices.Min();

    public static string[] Split(string text) => text.Split(',');

    public static System.Collections.Generic.Dictionary<string, int> Tally(string text) =>
        text.Split(' ').GroupBy(static w => w).ToDictionary(static g => g.Key, static g => g.Count());

    public static int Apply(int value, System.Func<int, int> f) => f(value);

    public static void Each(int[] items, System.Action<int> f) => System.Array.ForEach(items, f);
}
```
