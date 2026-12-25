# Binding

A claim runs the member it documents: its inputs fill the receiver and the first arguments, the call's own arguments
the rest, and C# binds what the claim lowers to, checked against that member.

| Topic | Codes | Section |
|---|---|---|
| inputs, arguments, lambdas, params | PM0524 | [Inputs and arguments](#inputs-and-arguments) |
| overloads | PM0531 | [Overloads](#overloads) |
| properties, operators, conversions | PM0531 | [Properties, operators and conversions](#properties-operators-and-conversions) |
| type arguments | PM0527 | [Type arguments](#type-arguments) |
| tasks | | [Async members](#async-members) |
| stand-ins, definitions | PM0525, PM0533 | [Stand-ins and definitions](#stand-ins-and-definitions) |
| indexers | PM0532 | [Members a claim can't document](#members-a-claim-cant-document) |
| C#'s warnings | PM0528 | [Compiler warnings](#compiler-warnings) |

This page's claims are about this library:

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Lib;

public readonly record struct Money(decimal Amount)
{
    public decimal Cents => Amount * 100;

    public Money Twice() => new(Amount * 2);

    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);

    public static implicit operator Money(decimal amount) => new(amount);

    public static explicit operator decimal(Money money) => money.Amount;
}

public static class Seq
{
    public static int Count(params int[] items) => items.Length;

    public static bool Any<T>(IEnumerable<T> items) => items.Any();

    public static int Apply(int x, Func<int, int> f) => f(x);

    public static async Task<int> SumAsync(int a, Task<int> b) => a + await b;

    public static async ValueTask<int> HalfAsync(ValueTask<int> n) => await n / 2;

    public static string Show(int n) => "int";

    public static string Show(long n) => "long";

    public static async Task<int> MapAsync(int x, Func<int, Task<int>> f) => await f(x);
}
```

## Inputs and arguments

The input before `--` is the receiver of an instance member, or a static member's first arguments:

```claims
Lib.Money.Twice
    Money(2) -- Twice() --> Money(4)

Lib.Seq.Apply
    3 -- Apply(x => x * 2) --> 6

Lib.Seq.Count
    Count(1, 2, 3) --> 3
    Count() --> 0
```

An argument C# can't convert is PM0524:

```claims refuses PM0524
Lib.Seq.Apply
    "three" -- Apply(x => x) --> 3
```

```text
PM0524 '"three" -- Apply(x => x) --> 3' does not compile against Seq.Apply(int, Func<int, int>): Argument 1: cannot convert from 'string' to 'int'
```

## Overloads

A claim runs the overload it documents, with its arguments cast to that overload's types; a typed hole picks it:

```claims
Lib.Seq.Show(int)
    Show(1) --> "int"

Lib.Seq.Show(long)
    Show(1) --> "long"
```

An `int` literal is cast to any number type that holds it, so `7` runs a documented `Show(short)` beside `Show(int)`.
Where a claim calls something else, C# picks the overload, and a number worked out picks the one its value would: with
`Show(int)` and `Show(long)`, `Show(3 + 4)` calls the first, as `Show(7)` does, and `Show(2147483647 + 1)` the second.

One whose arguments only another overload takes is PM0531:

```csharp refuses PM0531
public static class Errors
{
    /// <code>Count("a", "b") --> 2</code>
    public static int Count<TError>(params TError[] errors) => errors.Length;

    public static int Count<T>(params string[] errors) => 0;
}
```

```text
PM0531 'Count("a", "b") --> 2' calls Errors.Count<T>(params string[]), not Errors.Count<TError>(params TError[]): C# picks that overload for these arguments whatever types the call writes; give arguments only Errors.Count<TError>(params TError[]) takes
```

## Properties, operators and conversions

A property claim reads the property; an operator's claim runs the operator; a conversion's claim converts its input:

```claims
Lib.Money.Cents
    Money(2) -- Cents --> 200

Lib.Money.operator +
    Money(1) + Money(2) --> Money(3)

Lib.Money.implicit operator Money
    2.5 --> Money(2.5)

Lib.Money.explicit operator decimal
    Money(2.5) --> 2.5
```

A claim that never reads the property it documents is PM0531:

```claims refuses PM0531
Lib.Money.Cents
    Money(2) --> Money(2)
```

```text
PM0531 'Money(2) --> Money(2)' reads Money.Money(decimal), never Money.Cents: a claim on a property reads it; write it as the property of a value, such as x -- Cents
```

## Type arguments

A type argument comes from the claim's typed inputs, its lambdas' results or its outcome:

```claims
Lib.Seq.Any
    [1, 2] -- Any() --> true
```

One nothing states is PM0527, never invented:

```claims refuses PM0527
Lib.Seq.Any
    [] -- Any() --> false
```

```text
PM0527 '[] -- Any() --> false' never says what T is, nor does [], so Seq.Any<T>(IEnumerable<T>) has nothing to take it from; give an input, a lambda's result or the outcome a value of that type
```

## Async members

A claim never says async: a plain input at a `Task<T>` or `ValueTask<T>` is given completed, a lambda for a delegate returning a task is
written as its result, and the outcome is the awaited value:

```claims
Lib.Seq.SumAsync
    1, 2 -- SumAsync() --> 3

Lib.Seq.MapAsync
    2 -- MapAsync(x => x + 1) --> 3

Lib.Seq.HalfAsync
    4 -- HalfAsync() --> 2
```

## Stand-ins and definitions

A name the claim never defines, used in its outcome, is PM0525; define it in the block. A stand-in that a note or
`f(1) runs` checks is run ([06-outcomes.md](./06-outcomes.md#stand-ins)).

```claims refuses PM0525
Lib.Seq.Apply
    3 -- Apply(f) --> f(3)
```

```text
PM0525 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)
```

```claims
Lib.Seq.Apply
    (f = x => x * 2)
    3 -- Apply(f) --> 6
```

A claim that uses a refused definition is PM0533, and the definition reports why at its own line:

```claims refuses PM0520 PM0533
Lib.Seq.Apply
    # PM0520
    (a = Nope + 1)
    # PM0533
    a -- Apply(x => x) --> 4
```

```text
PM0520 'Nope' is not a definition, a lambda parameter, Seq.Apply(int, Func<int, int>) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]
PM0533 'a -- Apply(x => x) --> 4' uses a, whose definition at line 209 is refused, so the claim is not run; fix the definition
```

## Members a claim can't document

Claims on an indexer are PM0532:

```csharp refuses PM0532
public sealed class Row
{
    /// <code>Row()[1] --> 1</code>
    // PM0532
    public long this[int i] => i;
}
```

```text
PM0532 'this[]' is an indexer, and a claim documents a method, constructor, operator or property, so its claims are not run; move them to one
```

## Compiler warnings

A claim whose C# compiles with a warning is PM0528, a warning at the claim's line:

```csharp refuses PM0528
using System;

public static class Calc
{
    /// <code>2, 3 -- Add() --> 5</code>
    [Obsolete("use Sum")]
    public static int Add(int a, int b) => a + b;
}
```

```text
PM0528 '2, 3 -- Add() --> 5' compiles with C#'s warning CS0618: 'Calc.Add(int, int)' is obsolete: 'use Sum'
```
