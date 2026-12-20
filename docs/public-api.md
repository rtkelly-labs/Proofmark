# Using Proofmark.Cel from C#

Use `Parser.Parse` to read a rule, `Checker.Check` to check it against declared types, and
`Evaluator.Evaluate` to run it with values. Keep the parsed tree when the same rule runs against many inputs.

## Check a rule and run it

```csharp
using System;
using System.Collections.Generic;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;

var parsed = Parser.Parse("items.all(x, x > 0)");
var shape = Shape.Empty.WithVariable("items", ExprType.ListOf(ExprType.Int));
var check = Checker.Check(parsed, shape);
if (!check.Succeeded)
{
    foreach (var diagnostic in check.Diagnostics)
    {
        Console.WriteLine(diagnostic.Render());
    }
    return;
}

var bindings = new Dictionary<string, Value>(StringComparer.Ordinal)
{
    ["items"] = Value.List(Value.Of(2L), Value.Of(5L))
};

var result = Evaluator.Evaluate(parsed.Expression!, bindings, stepLimit: 1_000);
Console.WriteLine(result switch
{
    BoolValue b => b.Truth ? "pass" : "fail",
    ErrorValue e => $"{e.Code} {e.Message}",
    _ => "expected a Boolean rule"
});
```

This prints `pass`. Changing `5L` to `0L` prints `fail`. Removing the binding produces `PM0312`.
`Checker.Check(ParseResult, IShape)` also returns syntax diagnostics, so one check handles both stages.
For a Boolean-only application, check `check.Type.Equals(ExprType.Bool)` before accepting a rule.

## Choose the right entry point

| Consumer task | Public API |
| --- | --- |
| Parse a standalone rule | `Parser.Parse(string)` returns a `ParseResult` with an expression or diagnostics. |
| Embed a rule in a document | Pass `new Source(text, line, column)` to `Parser.Parse`. Lines and columns start at 1. Columns count UTF-16 code units. |
| Report an error | Branch on `Diagnostic.Code`. Use `Render()` for display or `Position`, `Related` and `MessageWith` for an editor. See the [error catalogue](errors.md). |
| Declare names | Build a `Shape` with `WithVariable` or implement `IShape`. `WithFunction` declares a signature for checking only. The evaluator runs built-ins. |
| Supply runtime data | Use `Value.Of`, `OfBytes`, `List`, `Map` and `Value.Null`. Use `long`, `ulong` and `double` for the corresponding numeric kinds. |
| Read a result | Match on the concrete value type. Handle `ErrorValue` separately from `Value.Null` and `Value.False`. |
| Format a rule | `Printer.Print(expr)` writes canonical syntax. Keep `Source.Text` for original spelling and comments. |

## Editors, generators and custom checkers

- `Lexer.Tokenize` exposes tokens and spans for highlighting. A successful scan alone does not establish valid syntax.
- Inspect `Expr` nodes to analyse a parsed tree. For `ComprehensionExpr`, read `Range`, `Variable` and `Macro`.
  The parser owns the expansion. Use `Checker.Check(expr, source, shape)` for a tree assembled in code.
- `TypeRules`, `OperatorRules.Resolve` and `MacroRules` let a host reuse individual typing rules.
  A missing match returns `null`. `ExprType.Error` represents a previous failure.
- `ValueOperations` works on values directly, outside the evaluator's step budget. Use `ValueOperations.Equal`
  for language equality and `Value.Equals` for .NET structural equality. For example, `1L` and `1UL` compare
  equal in the language and distinct as .NET values.

See [evaluation limits and regex support](design/cel.md#evaluation-and-bounds) before setting a step budget.
The [unshipped API file](../src/Proofmark.Cel/PublicAPI.Unshipped.txt) tracks individual signatures for review.
