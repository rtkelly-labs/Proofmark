# Overview

Proofmark is an executable specification engine for .NET: one-line claims about your code's behaviour, written beside
it, run as tests when you build. A claim names a member, runs it on an input and states the outcome; each becomes an
xUnit test, or a build error that says why it can't, so a library's documentation, examples and tests are the same
checked thing. [Vision](../VISION.md) says what it is for.

```csharp
using System.Linq;

namespace Shop;

public static partial class Cart
{
    /// <code>[1, 2, 3] -- Total() --> 6</code>
    public static int Total(int[] prices) => prices.Sum();
}
```

Documentation drifts from code, and tests hide what code does inside setup. A claim states one behaviour in one line,
next to the code it describes, and the build checks it: a claim that stops holding fails a test, and one that names
something the code doesn't have fails the build. So the docs, the tests and the examples are the same text. Every
example on these pages runs this way.

## Layers

| Layer | What it is | Example |
|---|---|---|
| expressions | [CEL](https://cel.dev), a small, typed, bounded expression language | `size(items) <= 10 && items.all(i, i > 0)` |
| extensions | what claims add to CEL: lambdas, named arguments, tags, arrows | `Map(x => x + 1)`, `Ok(2)` |
| claims | inputs, the call, and what it gives | `[1, 2] -- Total() --> 3` |

## Packages

| Package | What it does |
|---|---|
| `Proofmark.Testing` | runs claims as tests: install it in a test project; it carries the claim generator |
| `Proofmark.Cel` | parses, type-checks and evaluates strict CEL, with a bounded evaluator |
| `Proofmark.Claims` | reads claim lines, `.claims` blocks and Gherkin into claims |
| `Proofmark.Hosting` | lets a host read claims from another file format, with locations mapped back |

## Who it is for

- library authors who want their documented behaviour checked by the build ([Getting started](./02-getting-started.md));
- teams claiming the behaviour of a package they don't own, in `.claims` files ([Claims files](./04-claims-files.md));
- hosts that evaluate rules others write, with a bounded CEL evaluator ([Strict CEL](./10-cel.md)).

## At a glance

Each claim below is a doc comment on the `Shop` library, and runs.

A claim whose call takes every argument needs no inputs, and a block may define a name ([Claims](./03-claims.md)):

```csharp
using System;

namespace Shop;

public static partial class Cart
{
    /// <code>
    /// Apply(2, x => x + 1) --> 3
    /// (two = 2)
    /// two -- Apply(x => x + 1) --> 3
    /// </code>
    public static int Apply(int value, Func<int, int> f) => f(value);
}
```

An exception, lists, maps and holes ([Outcomes](./06-outcomes.md)):

```csharp
using System;
using System.Collections.Generic;
using System.Linq;

namespace Shop;

public sealed class EmptyCart() : Exception("the cart is empty");

public static partial class Cart
{
    /// <code>[] -- Cheapest() --> throws EmptyCart</code>
    public static int Cheapest(int[] prices) => prices.Length == 0 ? throw new EmptyCart() : prices.Min();

    /// <code>
    /// "a,b" -- Split() --> ["a", "b"]
    /// "a,b" -- Split() --> [_, "b"]
    /// </code>
    public static string[] Split(string text) => text.Split(',');

    /// <code>"a b a" -- Tally() --> {"a": 2, "b": 1}</code>
    public static Dictionary<string, int> Tally(string text) =>
        text.Split(' ').GroupBy(static w => w).ToDictionary(static g => g.Key, static g => g.Count());
}
```

Stand-ins checked for their calls ([Outcomes](./06-outcomes.md#stand-ins)):

```csharp
using System;

namespace Shop;

public static partial class Cart
{
    /// <code>
    /// [1] -- Each(f) --> f(1) runs
    /// [] -- Each(f) --> runs    (f not called)
    /// </code>
    public static void Each(int[] items, Action<int> f) => Array.ForEach(items, f);
}
```

A method, a property and a conversion of a value ([Binding](./07-binding.md)):

```csharp
namespace Shop;

public sealed record Money(decimal Amount)
{
    /// <code>Money(2.5) -- Twice() --> Money(5)</code>
    public Money Twice() => new(Amount * 2);

    /// <code>Money(2.5) -- Cents --> 250</code>
    public decimal Cents => Amount * 100;

    /// <code>2.5 --> Money(2.5)</code>
    public static implicit operator Money(decimal amount) => new(amount);
}
```

A claim that does not hold fails its test:

```csharp fails
using System.Linq;

namespace Shop;

public static class Prices
{
    /// <code>[1, 2] -- Total() --> 4</code>
    public static int Total(int[] prices) => prices.Sum();
}
```

```text
PM0501 [1, 2] -- Total() --> 4 does not hold: it gave 3
```

A claim that names nothing the code defines does not build ([Names](./05-names.md)):

```csharp refuses PM0520
using System.Linq;

namespace Shop;

public static class Prices
{
    /// <code>[1, 2] -- Total() --> Sum(3)</code>
    public static int Total(int[] prices) => prices.Sum();
}
```

```text
PM0520 'Sum' is not a definition, a lambda parameter, Prices.Total(int[]) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
```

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
| see the test a claim becomes | [Generator](./15-generator.md) |
| read claims from another file format | [Hosts](./13-hosts.md) |
| see what is defended | [Security](./16-security.md) |
| check claims from the command line | [CLI](./17-cli.md) |
| claim on code in Python, Go, Rust or another language | [Backends](./18-backends.md) |
| choose between claims and doctest, rustdoc or another tool | [Prior art](./19-prior-art.md) |
