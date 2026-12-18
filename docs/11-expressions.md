# Expressions

A claim's inputs, arguments and outcome are CEL expressions ([Strict CEL](./10-cel.md)), plus named arguments and
lambdas:

| Form | In a claim | In strict CEL |
|---|---|---|
| operators, built-ins, macros | yes | yes |
| named arguments | yes | PM0409 |
| lambdas | yes | PM0410 |
| optionals (`.?`, `optional.of`) | not run yet | yes |

```csharp
namespace Lib;

public static class Calc
{
    public static int Add(int a, int b) => a + b;

    public static long Sum(int[] xs) => System.Linq.Enumerable.Sum(xs);

    public static int[] Doubles(int[] xs) => System.Array.ConvertAll(xs, static x => x * 2);

    public static string Join(string a, string b) => a + b;

    public static bool Has(System.Collections.Generic.Dictionary<string, int> map, string key) => map.ContainsKey(key);

    public static int Apply(int value, System.Func<int, int> f) => f(value);

    public static int Fold(int[] xs, System.Func<int, int, int> f) => System.Linq.Enumerable.Aggregate(xs, f);

    public static string Pick(System.Func<string> f) => f();
}
```

## Operators and built-ins

Arithmetic, comparison, the ternary, `in`, `size()` and the string methods work in inputs and outcomes; in an outcome a
number compares by value, whatever its type:

```claims
Lib.Calc.Add
    2, 3 -- Add() --> 2 + 3
    2, 3 -- Add() --> 5 > 4 ? 5 : 0
    size("ab"), 3 -- Add() --> 5

Lib.Calc.Join
    "a" + "b", "c" -- Join() --> "abc"
    "a", "b" -- Join() --> "a" + "b"
    "a", "b" -- Join() --> "ab".startsWith("a") ? "ab" : ""

Lib.Calc.Has
    {"a": 1}, "a" -- Has() --> "a" in {"a": 1}
```

## Macros

`map`, `filter`, `all` and `exists` work in an outcome:

```claims
Lib.Calc.Doubles
    [1, 2] -- Doubles() --> [1, 2].map(x, x * 2)
    [1, 2] -- Doubles() --> [2, 4].filter(x, x > 0)

Lib.Calc.Sum
    [1, 2] -- Sum() --> [1, 2].all(x, x > 0) ? 3 : 0
```

## Named arguments and lambdas

Arguments may be named, in any order; a lambda takes one, several or no parameters:

```claims
Lib.Calc.Add
    Add(a: 2, b: 3) --> 5
    Add(b: 3, a: 2) --> 5

Lib.Calc.Apply
    3 -- Apply(x => x * 2) --> 6

Lib.Calc.Fold
    [1, 2, 3] -- Fold((a, b) => a + b) --> 6

Lib.Calc.Pick
    Pick(() => "a") --> "a"
```

A positional argument after a named one, a name twice, a lambda outside a call, and a parameter named twice:

```claims refuses PM0403 PM0404 PM0407 PM0408
Lib.Calc.Add
    # PM0403
    Add(a: 2, 3) --> 5
    # PM0404
    Add(a: 2, a: 3) --> 5
    # PM0407
    x => x, 3 -- Add() --> 5

Lib.Calc.Fold
    # PM0408
    [1, 2] -- Fold((a, a) => a) --> 1
```

```text
PM0403 a positional argument can't follow the named argument 'a'; name it too, or move it before 'a'
PM0404 the call names the argument 'a' twice; pass each argument once
PM0407 a lambda can only be an argument to a call or the value of a definition
PM0408 the lambda names 'a' twice; give each parameter its own name
```

## What a claim's CEL refuses

Mixed number types are CEL's type error:

```claims refuses PM0202
Lib.Calc.Add
    2, 3 -- Add() --> 1 + 1.5
```

```text
PM0202 '+' can't add an int and a double; convert one with int() or double()
```

Arithmetic in an input is a 64-bit CEL int, which an `int` parameter does not take, though a literal takes its
parameter's type:

```claims refuses PM0524
Lib.Calc.Add
    1 + 1, 3 -- Add() --> 5
```

```text
PM0524 '1 + 1, 3 -- Add() --> 5' does not compile against Calc.Add(int, int): Argument 1: cannot convert from 'long' to 'int'
```

`has()` is not run yet:

```claims refuses PM0522
Lib.Calc.Sum
    [1, 2] -- Sum() --> has({"a": 3}.a) ? 3 : 0
```

```text
PM0522 has({"a": 3}.a) is not run as a test yet
```
