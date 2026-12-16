# How every slice is proven

A slice is done when its behaviour is pinned by scenarios, not when its code exists. Coverage at 100% is the
floor that PR #2 enforces; the scenarios are the contract.

## Scenarios, written in house notation

Each suite is one cohesive xUnit v3 file per behaviour area (`Arithmetic.cs`, `Strings.cs`, `ParseErrors.cs`),
not one file per case. A scenario is a row a reader can check by eye:

```text
Given  self = {"total": 120, "items": [1, 2, 3]}
When   self.total > 100 && size(self.items) == 3
Then   true
```

In code that is a `[Theory]` over rows in house notation, so the test file reads like the docs:

```csharp
[Theory]
[InlineData("1 + 2",            "3")]
[InlineData("'ab' + 'c'",       "\"abc\"")]
[InlineData("[1, 2].map(x, x * 2)", "[2, 4]")]
public void Evaluates(string expression, string expected) => Scenario.Holds(expression, expected);
```

No Gherkin runner and no BDD package: Given/When/Then is the shape of the row and the helper, not a dependency.

## Failure scenarios assert the whole message

A failure scenario pins the exact text the user sees, caret and all. "Error is not null" never passes review.

```text
When   1 +
Then   error PM0103 at 1:4
       1 +
          ^ expected a value after '+', but the expression ended
```

The message contract, checked by a test over the error catalogue:

1. **Where**: line and column, the source line, and a caret under the fault.
2. **What was expected and what was found**, in Proofmark's words: `a number`, `a list`, `the end of the
   expression`. Never a .NET type (`JsonNode`, `Int64`), an exception name or a stack trace. The one exception:
   Reflective claim errors may name a .NET signature, because it is the reader's own code.
3. **One sentence, then an optional hint** when the fix is known:
   `'%' is remainder; for a percentage write 5pct`.
4. **Syntax outside the DSL says so**, and what to use instead:
   `Proofmark has no loops; use all(), exists(), map() or filter()`.
5. **A stable code** (`PM0103`). Each code lives in one catalogue (`docs/errors.md`), has at least one failure
   scenario, and a test fails if a code is unused, undocumented or duplicated.
6. **Errors are values.** Parse, type and evaluation errors come back as results; the public API never throws for
   bad input. A test feeds every catalogue scenario through every public entry point and asserts no exception.
7. **Bounded echo.** A message that lists names (fields, functions, states) shows at most 10, then "and N more",
   and quotes at most 60 characters of the input, so untrusted input can't flood a log or a PR comment.

## Laws (CsCheck), where they fit

- Print, then parse, gives the same tree (every slice that adds syntax).
- With extensions off, every accepted expression means what it means in CEL; turning extensions on never changes
  the meaning of an expression that parsed without them.
- Closed: every generated expression terminates within its cost limit, or fails with the cost error.
- `&&` and `||` absorb errors in both orders (`false && error` and `error && false` are both `false`).

## Outside proof

- Conformance: the cel-spec simple tests, filtered to the subset, run as scenarios. What is left out is a checked-in
  list with a reason per entry; the test fails if a listed case starts passing (the list must shrink, not rot).
- AOT smoke exercises every AOT-safe entry point with a real expression and a real failure message.
- Parity: the Resultful claim lines (slice 5).
