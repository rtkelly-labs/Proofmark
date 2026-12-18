# Outcomes

What follows `-->` is the outcome:

| Form | Checks | Section |
|---|---|---|
| a value | the call gives a value equal to it | [A value](#a-value), [A projection](#a-projection) |
| `throws` and a type | the call throws that exception | [throws](#throws) |
| `runs` | the call completes, whatever it gives | [runs](#runs) |
| a pattern with `_` | the call gives a value of that shape | [Holes](#holes) |
| `f(1) runs` | a stand-in was called with those arguments | [Stand-ins](#stand-ins) |
| `(f not called)`, after four spaces | a stand-in was not called | [Stand-ins](#stand-ins) |

This page's claims are about this library:

```csharp
namespace Lib;

public sealed record Failure(string Message);

public sealed class EmptyText() : System.Exception("no text");

/// <summary>Ok or failed; its own Equals compares by reference.</summary>
public sealed class Result(object? value, string message)
{
    public object? Value => value;

    public string Message => message;
}

public static class Text
{
    public static Result Parse(string text) => int.TryParse(text, out var n) ? new(n, "") : new(null, "not a number");

    public static System.Collections.Generic.List<int> Split(string text) =>
        [.. System.Linq.Enumerable.Select(text.Split(','), int.Parse)];

    public static System.Collections.Generic.Dictionary<string, int> Tally(string text) =>
        System.Linq.Enumerable.ToDictionary(System.Linq.Enumerable.GroupBy(text.Split(' '), w => w), g => g.Key, g => System.Linq.Enumerable.Count(g));

    public static int Length(string text) => text.Length == 0 ? throw new EmptyText() : text.Length;

    public static int OrElse(int? value, System.Func<int> fallback) => value ?? fallback();

    public static void Each(int[] items, System.Action<int> visit) => System.Array.ForEach(items, visit);

    public static Boxed<T> Wrap<T>(T value) => new(value);
}

/// <summary>Its own Equals compares by reference.</summary>
public sealed class Boxed<T>(T value)
{
    public T Value => value;
}
```

```csharp
[assembly: Proofmark.Testing.ProofmarkNamespace("Lib")]
```

## A value

A list compares item by item, a map key by key:

```claims
M:Lib.Text.Split(System.String)
    "1,2,3" -- Split() --> [1, 2, 3]

M:Lib.Text.Tally(System.String)
    "a b a" -- Tally() --> {"a": 2, "b": 1}
```

A failing claim shows what the call gave:

```claims fails
M:Lib.Text.Split(System.String)
    "1,2" -- Split() --> [1, 2, 3]
```

```text
PM0501 "1,2" -- Split() --> [1, 2, 3] does not hold: it gave [1, 2]
```

## A projection

A registered `[ProofmarkProjection]` method says how claims compare a type whose own `Equals` doesn't compare by value:

```csharp
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Results))]

namespace Lib;

public static class Results
{
    public static Result Ok(object value) => new(value, "");

    public static Failure Fail(string message) => new(message);

    public static Boxed<T> Box<T>(T value) => new(value);

    [Proofmark.Testing.ProofmarkProjection]
    public static object CompareAs(Result result) => result.Value is { } value ? ("Ok", value) : new Failure(result.Message);

    [Proofmark.Testing.ProofmarkProjection]
    public static object CompareAs<T>(Boxed<T> boxed) => ("Box", boxed.Value);
}
```

```claims
M:Lib.Text.Parse(System.String)
    "1" -- Parse() --> Ok(1)
```

```claims fails
M:Lib.Text.Parse(System.String)
    "1" -- Parse() --> Ok(2)
```

```text
PM0501 "1" -- Parse() --> Ok(2) does not hold: it gave ("Ok", 1)
```

A projection over a generic type takes it over its own type parameters, and is registered for each closed type the
claims compare:

```claims
M:Lib.Text.Wrap``1(``0)
    1 -- Wrap() --> Box(1)
    "a" -- Wrap() --> Box("a")
```

Any other generic shape is PM0526:

```csharp refuses PM0526
// PM0526
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tags))]

namespace Lib;

public static class Tags
{
    [Proofmark.Testing.ProofmarkProjection]
    public static object CompareAs<T>(T value) => value!;
}
```

```text
PM0526 Tags.CompareAs can't be a projection: a generic projection takes a generic type over its own type parameters, each without constraints, such as CompareAs<T>(Result<T> result)
```

## throws

`throws` names the exception the call throws:

```claims
M:Lib.Text.Split(System.String)
    "1,x" -- Split() --> throws System.FormatException

M:Lib.Text.Length(System.String)
    "" -- Length() --> throws EmptyText
```

```claims fails
M:Lib.Text.Split(System.String)
    "1" -- Split() --> throws System.FormatException

M:Lib.Text.Length(System.String)
    "" -- Length() --> throws System.ArgumentException
```

```text
PM0501 "1" -- Split() --> throws System.FormatException does not hold: it threw nothing
PM0501 "" -- Length() --> throws System.ArgumentException does not hold: it threw EmptyText: no text
```

## runs

`--> runs` claims only that the call completes without throwing; it works on a member that returns nothing:

```claims
M:Lib.Text.Split(System.String)
    "1,2" -- Split() --> runs

M:Lib.Text.Each(System.Int32[],System.Action{System.Int32})
    [1] -- Each(f) --> runs
```

```claims fails
M:Lib.Text.Length(System.String)
    "" -- Length() --> runs
```

```text
PM0501 "" -- Length() --> runs does not hold: it threw EmptyText: no text
```

## Holes

`_` matches any value as a list's item, a map's value or a call's argument:

```claims
M:Lib.Text.Split(System.String)
    "1,2,3" -- Split() --> [_, 2, _]

M:Lib.Text.Tally(System.String)
    "a b a" -- Tally() --> {"a": _, "b": 1}

M:Lib.Text.Parse(System.String)
    "1" -- Parse() --> Ok(_)
```

A call with holes matches a value projected as its name and arguments, `("Ok", 1)` for `Ok(_)`:

```claims fails
M:Lib.Text.Parse(System.String)
    "x" -- Parse() --> Ok(_)
    # gives Failure { Message = not a number }
```

With every argument a hole, a call also matches any projected value of its result type:

```claims
M:Lib.Text.Parse(System.String)
    "x" -- Parse() --> Fail(_)
    "x" -- Parse() --> Failure(_)
```

A list with holes has a length, and a map with holes has exactly its keys:

```claims fails
M:Lib.Text.Split(System.String)
    "1,2" -- Split() --> [_, 2, _]

M:Lib.Text.Tally(System.String)
    "a b" -- Tally() --> {"a": _}
```

```text
PM0501 "1,2" -- Split() --> [_, 2, _] does not hold: it gave [1, 2]
PM0501 "a b" -- Tally() --> {"a": _} does not hold: it gave {"a": 1, "b": 1}
```

`_` anywhere else is PM0522:

```claims refuses PM0522
M:Lib.Text.Split(System.String)
    # PM0522
    "1" -- Split() --> _
    # PM0522
    "1" -- Split() --> [_ + 1]
```

```text
PM0522 '--> _' says nothing about what the call gives; write --> runs to claim only that it completes
PM0522 '_' matches any value only in an outcome, as a list's item, a map's value or a call's argument, such as Fail(_)
```

## Stand-ins

A name the claim passes at a delegate parameter and never defines is a stand-in, which records its calls and returns
a default; one used anywhere else is PM0525 ([07-binding.md](./07-binding.md#stand-ins-and-definitions)). A note after four spaces checks it was not called; `--> f(1) runs` that it was called with those arguments:

```claims
M:Lib.Text.OrElse(System.Nullable{System.Int32},System.Func{System.Int32})
    5 -- OrElse(f) --> 5    (f not called)
    5 -- OrElse(() => 99) --> 5    (fallback not called)
    null -- OrElse(f) --> 0

M:Lib.Text.Each(System.Int32[],System.Action{System.Int32})
    [1, 2] -- Each(f) --> f(1) runs
```

```claims fails
M:Lib.Text.OrElse(System.Nullable{System.Int32},System.Func{System.Int32})
    null -- OrElse(f) --> 0    (f not called)

M:Lib.Text.Each(System.Int32[],System.Action{System.Int32})
    [2] -- Each(f) --> f(1) runs
```

```text
PM0502 f was called once, with (); the claim says it was not called
PM0501 [2] -- Each(f) --> f(1) runs does not hold: f was called once, with (2)
```
