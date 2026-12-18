# Expressions

A claim's inputs, arguments and outcome are CEL expressions ([Strict CEL](./10-cel.md)), plus named arguments and
lambdas.

```csharp
namespace Lib;

public static class Calc
{
    public static int Add(int a, int b) => a + b;

    public static long Sum(int[] xs) => System.Linq.Enumerable.Sum(xs);

    public static int[] Doubles(int[] xs) => System.Array.ConvertAll(xs, static x => x * 2);

    public static string Join(string a, string b) => a + b;

    public static bool Has(System.Collections.Generic.Dictionary<string, int> map, string key) => map.ContainsKey(key);
}
```

## Operators, macros and named arguments

```claims
M:Lib.Calc.Add(System.Int32,System.Int32)
    2, 3 -- Add() --> 2 + 3
    2, 3 -- Add() --> 5 > 4 ? 5 : 0
    Add(a: 2, b: 3) --> 5
    Add(b: 3, a: 2) --> 5

M:Lib.Calc.Doubles(System.Int32[])
    [1, 2] -- Doubles() --> [1, 2].map(x, x * 2)
    [1, 2] -- Doubles() --> [2, 4].filter(x, x > 0)

M:Lib.Calc.Sum(System.Int32[])
    [1, 2] -- Sum() --> [1, 2].all(x, x > 0) ? 3 : 0

M:Lib.Calc.Join(System.String,System.String)
    "a" + "b", "c" -- Join() --> "abc"
    "a", "b" -- Join() --> "a" + "b"

M:Lib.Calc.Has(System.Collections.Generic.Dictionary{System.String,System.Int32},System.String)
    {"a": 1}, "a" -- Has() --> "a" in {"a": 1}
```

## What a claim's CEL refuses

Mixed number types are CEL's type error:

```claims refuses PM0202
M:Lib.Calc.Add(System.Int32,System.Int32)
    2, 3 -- Add() --> 1 + 1.5
```

```text
PM0202 '+' can't add an int and a double; convert one with int() or double()
```

Arithmetic in an input is a 64-bit CEL int, which an `int` parameter does not take; a literal takes its parameter's type:

```claims refuses PM0524
M:Lib.Calc.Add(System.Int32,System.Int32)
    1 + 1, 3 -- Add() --> 5
```

```text
PM0524 '1 + 1, 3 -- Add() --> 5' does not compile against Calc.Add(int, int): Argument 1: cannot convert from 'long' to 'int'
```

`has()` is not run yet:

```claims refuses PM0522
M:Lib.Calc.Sum(System.Int32[])
    [1, 2] -- Sum() --> has({"a": 3}.a) ? 3 : 0
```

```text
PM0522 has({"a": 3}.a) is not run as a test yet
```
