# Strict CEL

`Proofmark.Cel` parses, type-checks and evaluates [CEL](https://cel.dev) on its own, with no claims: each step returns a
result, never throws. It is NativeAOT- and trim-safe, and reaches nothing of its host, so it can run rules others write.

## Parse, check, evaluate

| Step | Call | A failure is |
|---|---|---|
| parse | `Parser.Parse(text)` | a diagnostic, PM01xx or PM04xx |
| check | `Checker.Check(parsed, shape)` | a diagnostic, PM02xx |
| evaluate | `Evaluator.Evaluate(expression, bindings)` | an `ErrorValue`, PM03xx |

```csharp
using System.Collections.Generic;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Rules;

public static class Cel
{
    /// <code>
    /// "1 + 2 * 3" -- Run() --> "7"
    /// "[1, 2].map(x, x * 2)" -- Run() --> "[2, 4]"
    /// </code>
    public static string Run(string text)
    {
        var parsed = Parser.Parse(text);
        if (!parsed.Succeeded)
        {
            return parsed.Diagnostics[0].ToString();
        }

        var types = Checker.Check(parsed, Shape.Empty);
        if (!types.Succeeded)
        {
            return types.Diagnostics[0].ToString();
        }

        var value = Evaluator.Evaluate(parsed.Expression!, new Dictionary<string, Value>());
        return value is ErrorValue error ? error.Code : value.ToString();
    }
}
```

## Variables

A shape types the variables, and the evaluation binds their values:

```csharp
using System.Collections.Generic;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Rules;

public static class Ages
{
    /// <code>
    /// 20 -- Adult() --> "true"
    /// 12 -- Adult() --> "false"
    /// </code>
    public static string Adult(long age)
    {
        var parsed = Parser.Parse("age >= 18");
        var types = Checker.Check(parsed, Shape.Empty.WithVariable("age", ExprType.Int));
        if (!types.Succeeded)
        {
            return types.Diagnostics[0].ToString();
        }

        return Evaluator.Evaluate(parsed.Expression!, new Dictionary<string, Value> { ["age"] = new IntValue(age) }).ToString();
    }
}
```

## A step limit

An evaluation stops after its step limit, a million by default:

```csharp
using System.Collections.Generic;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Rules;

public static class Limits
{
    /// <code>
    /// "[1, 2, 3].map(x, x * x)" -- Bounded() --> "error(PM0318 the evaluation took more than 5 steps; it does too much work to finish)"
    /// </code>
    public static string Bounded(string text) =>
        Evaluator.Evaluate(Parser.Parse(text).Expression!, new Dictionary<string, Value>(), stepLimit: 5).ToString();
}
```

## Refusals

A parse error, a type error and a runtime error each carry a code, listed in [Errors](./12-errors.md):

```claims
M:Rules.Cel.Run(System.String)
    "1 +" -- Run() --> "PM0103 expected a value after '+', but the expression ended"
    "'a' + 1" -- Run() --> "PM0202 '+' can't add a string and an int; convert one with string() or int()"
    "1 / 0" -- Run() --> "PM0302"
```

Strict CEL refuses the claim forms, named arguments and lambdas ([Expressions](./11-expressions.md)):

```claims
M:Rules.Cel.Run(System.String)
    "f(x: 1)" -- Run() --> "PM0409 named arguments aren't CEL; pass 'x' by position"
    "f(() => 1)" -- Run() --> "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)"
```
