# Names

Besides its lambda parameters and its block's definitions, a claim names these:

| Name | Needs | Section |
|---|---|---|
| the documented member and its own type | nothing | [The member and its own type](#the-member-and-its-own-type) |
| any public type, written in full | nothing | [Any public type, in full](#any-public-type-in-full) |
| a registered class's static members | `ProofmarkFunctions` | [Registered classes](#registered-classes) |
| an imported namespace's types, bare | `ProofmarkNamespace` | [Imported namespaces](#imported-namespaces) |
| a file's imported namespace's types, bare | a `using` line | [A file's own imports](#a-files-own-imports) |

This page's claims are about this library:

```csharp
namespace Lib
{
    public sealed record Root(int N);
}

namespace Lib.Time
{
    public readonly record struct Span(int Days)
    {
        public static Span Zero => new(0);
    }

    public sealed class BadSpan : System.Exception { }
}

namespace Lib.Time.Units
{
    public readonly record struct Week(int N);
}

namespace Lib.Other
{
    public readonly record struct Span(int Days);
}

namespace Lib.Calendar
{
    public readonly record struct Month(int N);

    public readonly record struct Day(int N)
    {
        public Day Plus(Lib.Time.Span span) => new(N + span.Days);

        public static Day Of(int n) => n < 0 ? throw new Lib.Time.BadSpan() : new(n);
    }
}
```

## The member and its own type

The documented member is named bare, through its type, or in full; its own type is named bare:

```claims
M:Lib.Calendar.Day.Of(System.Int32)
    Of(1) --> Day(1)
    Day.Of(1) --> Day(1)
    Lib.Calendar.Day.Of(1) --> Day(1)
```

A claim that calls another member is PM0531 ([07-binding.md](./07-binding.md) has the rest):

```claims refuses PM0531
M:Lib.Calendar.Day.Of(System.Int32)
    Day(1).Plus(Lib.Time.Span(1)) --> Day(2)
```

```text
PM0531 'Day(1).Plus(Lib.Time.Span(1)) --> Day(2)' calls Day.Plus(Span), never Day.Of(int): a claim exercises its documented member; write it as a call of Of
```

## Any public type, in full

A type written in full needs no registration; the longest leading part that names a type is the type:

```claims
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    Day(1) -- Plus(Lib.Time.Span(2)) --> Day(3)
    Day(1) -- Plus(Lib.Time.Span.Zero) --> Day(1)

M:Lib.Calendar.Day.Of(System.Int32)
    Of(-1) --> throws Lib.Time.BadSpan
```

A name that is no public type is PM0520:

```claims refuses PM0520
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    Day(1) -- Plus(Lib.Time.Nope(2)) --> Day(3)
```

```text
PM0520 'Lib.Time.Nope' is not a public type of the namespace Lib.Time
```

## Registered classes

A class the test project registers is named bare, and so are its public static members:

```csharp
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tests.Spans))]

namespace Lib.Tests;

public static class Spans
{
    public static Lib.Time.Span Two => new(2);
}
```

```claims
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    Day(1) -- Plus(Two) --> Day(3)
    Day(1) -- Plus(Spans.Two) --> Day(3)
```

A name two registered classes define is PM0521:

```csharp refuses PM0521
[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tags), typeof(Lib.Others))]

namespace Lib;

public static class Tags { public static int Two => 2; }

public static class Others { public static int Two => 2; }

public static class Calc
{
    /// <code>Two, 3 -- Add() --> 5</code>
    public static int Add(int a, int b) => a + b;
}
```

```text
PM0521 'Two' is registered by Tags and Others; write Lib.Tags.Two or Lib.Others.Two, or register only one of them
```

## Imported namespaces

`ProofmarkNamespace` imports a namespace's types for every claim of the project:

```csharp
[assembly: Proofmark.Testing.ProofmarkNamespace("Lib.Time")]
```

```claims
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    Day(1) -- Plus(Span(2)) --> Day(3)

M:Lib.Calendar.Day.Of(System.Int32)
    Of(-1) --> throws BadSpan
```

An import holds its own namespace's types, not its parent's or its children's:

```claims refuses PM0520
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    # PM0520
    Day(1) -- Plus(Span(Root(2).N)) --> Day(3)
    # PM0520
    Day(1) -- Plus(Span(Week(2).N)) --> Day(3)
```

```text
PM0520 'Root' is the type Lib.Root, which a claim names bare only when its namespace is imported or it is registered; write it qualified, Lib.Root, or import its namespace with [assembly: ProofmarkNamespace("Lib")]
PM0520 'Week' is the type Lib.Time.Units.Week, which a claim names bare only when its namespace is imported or it is registered; write it qualified, Lib.Time.Units.Week, or import its namespace with [assembly: ProofmarkNamespace("Lib.Time.Units")]
```

The documented member's own namespace is not imported:

```claims refuses PM0520
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    Day(1) -- Plus(Span(Month(2).N)) --> Day(3)
```

```text
PM0520 'Month' is the type Lib.Calendar.Month, which a claim names bare only when its namespace is imported or it is registered; write it qualified, Lib.Calendar.Month, or import its namespace with [assembly: ProofmarkNamespace("Lib.Calendar")]
```

## A file's own imports

A `using` line above a `.claims` file's first member imports for that file alone:

```claims
using Lib
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    Day(1) -- Plus(Span(Root(2).N)) --> Day(3)
```

A name two imports hold is PM0521:

```claims refuses PM0521
using Lib.Other
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    Day(1) -- Plus(Span(2)) --> Day(3)
```

```text
PM0521 'Span' is a type of more than one imported namespace; write Lib.Time.Span or Lib.Other.Span
```

Written in full, it binds:

```claims
using Lib.Other
M:Lib.Calendar.Day.Plus(Lib.Time.Span)
    Day(1) -- Plus(Lib.Time.Span(2)) --> Day(3)
```

A `using` that names no namespace is PM0520:

```claims refuses PM0520
# PM0520
using Lib.Nope
M:Lib.Calendar.Day.Of(System.Int32)
    Of(1) --> Day(1)
```

```text
PM0520 'using Lib.Nope' names no namespace of the project or the assemblies it references
```

A `using` below a member is PM0529:

```claims refuses PM0529
M:Lib.Calendar.Day.Of(System.Int32)
    Of(1) --> Day(1)
# PM0529
using Lib
```

```text
PM0529 'using Lib' comes after the first member; put each using line above it
```
