# Claims

A claim is one line: inputs, `--`, the call, `-->`, and what it gives. Which member it runs is in
[Binding](./07-binding.md), and what may follow `-->` in [Outcomes](./06-outcomes.md).

| Part | Example | Section |
|---|---|---|
| arrows | `2, 3 -- Add() --> 5`, `2, 3 ── Add() ──▶ 5` | [Arrows](#arrows) |
| a tail | `    adds them`, after four spaces | [Tails](#tails) |
| a definition | `(two = 2)` | [Definitions](#definitions) |
| no `await` | `Add(2, 3)` | [No async](#no-async) |
| doc comments | `<code>2, 3 -- Add() --> 5</code>` | [Doc comments](#doc-comments) |
```csharp
namespace Lib;

public static class Calc
{
    /// <code>2, 3 -- Add() --> 5</code>
    public static int Add(int a, int b) => a + b;

    public static int Less(int a, int b) => a - b;
}
```

## Arrows

ASCII arrows (`--`, `-->`) take a space each side, Unicode ones (`──`, `──▶`) need none; an input may be labelled, and a
claim with every argument in its call needs no `--`:

```claims
Lib.Calc.Add
    2, 3 -- Add() --> 5
    2, 3 ── Add() ──▶ 5
    Add(2, 3) --> 5
    2, 3 ──Add()──▶ 5
    a: 2, 3 -- Add() --> 5
```

Arrows without spaces are no claim:

```claims refuses PM0530
Lib.Calc.Add
    # PM0530
    2, 3 --Add()--> 5
```

```text
PM0530 '2, 3 --Add()--> 5' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment
```

A claim has one call:

```claims refuses PM0620
Lib.Calc.Add
    2 -- Add(1) -- Add(1) --> 4
```

```text
PM0620 a claim has one call under test, but this one has 2 '--'; chain the calls in one operation, or move setup into a given
```

## Tails

After four spaces, a claim may end in prose:

```claims
Lib.Calc.Add
    2, 3 -- Add() --> 5    adds them
```

A check in brackets is `(x not called)` alone ([Stand-ins](./06-outcomes.md#stand-ins)):

```claims refuses PM0510
Lib.Calc.Add
    2, 3 -- Add() --> 5    (log(1) runs)
```

```text
PM0510 notes are prose or (x not called); move 'log(1) runs' to the outcome
```

## Definitions

A definition on its own line names a value for every claim of its member's block, above or below it:

```claims
Lib.Calc.Add
    two, 3 -- Add() --> 5
    (two = 2)
```

Under another member, the name is undefined:

```claims refuses PM0525
Lib.Calc.Add
    (two = 2)
    two, 3 -- Add() --> 5

Lib.Calc.Less
    # PM0525
    two, 1 -- Less() --> 1
```

```text
PM0525 'two' is a stand-in, which is not run as a test yet; define it in the block, such as (two = x => x + 1)
```

## Steps

A definition of a call is a step: a claim names it as its call, and its input fills the first place, or the `_`:

```claims
Lib.Calc.Add
    (add3 = Add(3))
    4 -- add3 --> 7

Lib.Calc.Less
    (from10 = Less(10, _))
    15 -- from10 --> -5
```

A failure names the step it applied:

```claims fails
Lib.Calc.Add
    (add3 = Add(3))
    4 -- add3 --> 8
```

```text
PM0501 4 -- add3 --> 8 (add3 is Add(3)) does not hold: it gave 7
```

A step with two holes is PM0522, and so is a claim that uses it:

```claims refuses PM0522
Lib.Calc.Less
    # PM0522
    (both = Less(_, _))
    # PM0522
    1 -- both --> 0
```

```text
PM0522 a step takes one input, so it has one '_'; make another step for the other
PM0522 'both' is a step whose definition is refused, so the claim is not run; fix the definition
```

## No async

A claim never says `await`; a task is awaited for it ([Async members](./07-binding.md#async-members)):

```claims refuses PM0511
Lib.Calc.Add
    await Add(2, 3) --> 5
```

```text
PM0511 Proofmark has no async: tasks are awaited for you; write Add(2, 3)
```

## Doc comments

In a doc comment, claims stand in a `<code>` or `<code lang="claims">` block, on its lines or inline; XML entities are
read as their characters, and a block of another `lang` is left alone:

```csharp
namespace Lib;

public static class Doc
{
    /// <code>
    /// 1 -- Twice() --&gt; 2
    /// 2 -- Twice() --> 4
    /// </code>
    public static int Twice(int x) => x * 2;

    /// <code>true &amp;&amp; false -- Both() --> false</code>
    public static bool Both(bool x) => x;

    /// <code lang="claims">
    /// 1 -- Thrice() --> 3
    /// </code>
    /// <code lang="csharp">
    /// while (x --> 0) { }
    /// </code>
    public static int Thrice(int x) => x * 3;
}
```

A `<code>` block that never closes:

```csharp refuses PM0534
namespace Lib;

public static class Open
{
    /// <code>
    /// 1 -- Twice() --> 2
    public static int Twice(int x) => x * 2;
}
```

```text
PM0534 this <code> block has claims but never closes, so they are not run; end it with </code>
```
