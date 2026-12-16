# Slices

Each slice is one PR on the real previous branch, written as shipped code with no stand-in cores, and each one is
proven before the next starts. Every slice ships:

- its scenario suites and failure suite, with exact messages ([testing.md](testing.md));
- PublicAPI.Unshipped.txt entries;
- 100% line and branch coverage;
- AOT smoke for any new AOT-safe entry point;
- docs updated with house-notation examples.

"Refuses" lists what the slice must reject, each with a failure scenario. Error codes are indicative.

---

## 1. Syntax tree, lexer and Pratt parser

**Ships:**

- An immutable syntax tree with CEL's node kinds: literal, identifier, select, call, list, map, index, unary,
  binary, conditional and comprehension.
- A hand-written lexer covering CEL's lexis: int, uint (`2u`), double, string (raw and triple-quoted), bytes, bool,
  null, and `//` comments.
- A Pratt parser with CEL's precedence, and a printer.
- Macros (`has`, `all`, `exists`, `exists_one`, `map`, `filter`) recognised at parse time, as CEL does.
- A public `Parse` that returns a tree or diagnostics, and never throws.

**Behaviour scenarios:**

```text
1 + 2 * 3          ──▶  (1 + (2 * 3))
a.b[0].c           ──▶  select(index(select(a, b), 0), c)
x ? y : z ? 1 : 2  ──▶  (x ? y : (z ? 1 : 2))
r'\d+'             ──▶  "\\d+"
0x1Fu              ──▶  31u
```

**Refuses (failure suite):**

| Input | Message |
|---|---|
| `1 +` | `PM0103 expected a value after '+', but the expression ended` |
| `(1 + 2` | `PM0104 '(' at 1:1 is never closed; expected ')'` |
| `'abc` | `PM0105 this string is never closed; strings end on the same line unless written ''' or """` |
| `a = 1` | `PM0110 Proofmark has no assignment; did you mean '=='?` |
| `for x in y` | `PM0111 'for' is reserved and Proofmark has no loops; use all(), exists(), map() or filter()` |
| `let x = 1` | `PM0111 'let' is reserved and Proofmark has no variables; use the value directly` |
| nesting past the depth limit | `PM0120 the expression nests deeper than 32 levels` |
| over the length limit | `PM0121 the expression is longer than the limit of 4,096 characters` |

**Proven by:**

- Parse scenarios over every node kind and every precedence pair.
- The cel-conformance `parse` file's parse-only cases.
- A CsCheck law: printing a tree and parsing it again gives the same tree.
- A grammar-inventory test that lists the token and node kinds (see [scope.md](scope.md) rule 3).

**Not in this slice:** evaluation, types and extensions.

---

## 2. Checker and Data evaluator over JSON

**Ships:**

- A type checker over declared variables, run before evaluation.
- CEL's value model: int, uint, double, bool, string, bytes, null, list, map, timestamp and duration, with
  heterogeneous numeric equality.
- The Data evaluator over `System.Text.Json` values.
- Commutative `&&` and `||`, where errors are absorbed whichever side they are on.
- Errors as values throughout.
- The standard functions in Kubernetes validation rules: `size`, `contains`, `startsWith`, `endsWith`, `matches`
  (RE2 semantics, on .NET's non-backtracking engine), `timestamp`, `duration`, and the list functions `sum`, `min`
  and `max`.

**Behaviour scenarios:**

```text
Given self = {"total": 120, "items": [1, 2, 3]}
self.total > 100 && size(self.items) == 3   ──▶  true
self.items.all(i, i > 0)                    ──▶  true
1 == 1.0                                    ──▶  true
self.missing == 1 || true                   ──▶  true     (error absorbed)
true || self.missing == 1                   ──▶  true     (either order)
```

**Refuses:**

| Input | Message |
|---|---|
| `self.missing` | `PM0201 'self' has no field 'missing'; it has: total, items` |
| `'a' + 1` | `PM0202 '+' can't add a string and an int; convert one with string() or int()` |
| `1 / 0` | `PM0203 division by zero` |
| `9223372036854775807 + 1` | `PM0204 int overflow: the result is outside the 64-bit range` |
| `size(1)` | `PM0205 size() takes a string, bytes, list or map, not an int` |
| `'x'.matches('(a')` | `PM0206 the regular expression '(a' is invalid: '(' at 1 is never closed` |
| `undeclared` | `PM0207 'undeclared' is not declared; the declared variables are: self` |

**Proven by:**

- The cel-conformance subset, pinned to `cel-expr/cel-conformance@52622f3`. It runs: basic, logic, macros,
  string, lists, integer_math, fp_math, timestamps, and parts of comparisons, conversions, fields and parse.
- The skip list is checked in with a reason for each entry, and a skipped case that starts passing fails the
  build.
- Matchmark's rule tests are ported as scenarios. Where Matchmark differs from CEL, the plan follows CEL and lists
  the difference. Examples: Matchmark evaluates while it parses, throws on an error inside `&&`, keeps decimal
  numbers, and has no `in` over maps.
- AOT smoke: parse, check and evaluate one rule, and print one error.

**Not in this slice:** proto messages, enums, wrappers, `dyn`/`type`, containers, two-variable comprehensions, and
the extension libraries (strings, sets, lists, IP/CIDR, optionals). Those are a named phase two that waits for a
consumer.

---

## 3. Closed evaluator

**Ships:**

- An entry point that takes only host-registered functions and declared variables. It has no reflection, no clock,
  no I/O and no environment.
- A static cost estimate, made before running and rejected over the limit.
- A runtime cost counter, so evaluation always terminates.
- The `matches` pattern must be a literal, compiled once, with a length cap.

**Behaviour scenarios:**

```text
Given host function above(x, n) and delta = 0.07
above(delta, 0.05)                            ──▶  true
[1, 2, 3].map(x, x * 2)                       ──▶  [2, 4, 6]    cost 7 of 1,000
```

**Refuses:**

| Input | Message |
|---|---|
| a nested `map` over a large list | `PM0301 this rule may cost up to 1,048,576, over the limit of 10,000; the costliest part is 'xs.map(x, ys.map(...))'` |
| runtime over budget | `PM0302 evaluation stopped at the cost limit of 10,000` |
| `self.matches(pattern)` | `PM0303 in a closed rule the pattern for matches() must be a literal string` |
| `unknownFn(1)` | `PM0304 'unknownFn' is not one of this rule set's functions: above, below, delta` |

**Proven by:**

- A CsCheck termination law: every generated expression finishes within its limit, or fails with PM0301 or
  PM0302.
- Cost scenarios.
- A boundary test: the Closed entry point's assembly-level dependency graph never reaches `System.Reflection`.
  This is enforced by a separate assembly or an analyzer (see the questions).
- AOT smoke.

---

## 4. Extensions (opt-in, each separately)

**Ships:** lambdas, tags, transitions and quantities. Each one is enabled on its own and desugars as shown in
[scope.md](scope.md). Plugins register tags, functions, units and printers in plain C#.

**Behaviour scenarios:**

```text
Ok 1                ──▶  Ok(1)
Some (Some "x")     ──▶  Some(Some("x"))
30s                 ──▶  duration("30s")
5pct                ──▶  percent(5)
[1, 2].map(x => x + 1)  ──▶  [2, 3]
```

**Refuses:**

| Input | Message |
|---|---|
| `5%` with quantities on | `PM0401 '%' is remainder; for a percentage write 5pct` |
| `Fail ["x"]` | `PM0402 'Fail [...]' already means indexing; write Fail(["x"])` |
| `Ok -1` | `PM0403 'Ok -1' already means subtraction; write Ok(-1)` |
| `2u` as a unit | `PM0404 'u' can't be a unit: 2u is an unsigned int` (raised when the plugin is registered) |
| `{name: Rex}` | `PM0405 map keys and values are expressions; write {'name': 'Rex'} or Pet{name: 'Rex'}` |
| `1h30m` | `PM0406 a quantity has one number and one unit; write 90m` |
| `x => x + 1` outside an argument | `PM0407 a lambda can only be an argument to a call` |

**Proven by:**

- Desugaring scenarios.
- The law that extensions never change CEL meaning: the whole conformance subset parses to identical trees with
  every extension on and off.
- One failure scenario for each clash in the table above.

---

## 5. Claims and the Reflective evaluator

**Ships:**

- The claim record: `inputs ── Call(args) ──▶ outcome    notes`, plus the static and conversion forms.
- Four outcome forms, which belong to the claim record and not to expressions: a value, `throws Name`,
  `expr runs` and `await expr`.
- `(name = lambda)` definitions, and stand-ins that record their calls.
- Checked `(x not called)` notes.
- A Reflective evaluator in its own assembly, marked `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`, for
  test time only.

**Behaviour scenarios:**

```text
Ok 1 ── Map(x => x + 1) ──▶ Ok 2
Fail "sold out" ── Map(f) ──▶ Fail "sold out"    (f not called)
None ── Switch(someFunc, noneFunc) ──▶ noneFunc(None) runs    (someFunc not called)
```

**Refuses:**

| Input | Message |
|---|---|
| a claim that doesn't hold | `PM0501 Ok 1 ── Map(x => x + 1) ──▶ Ok 3 does not hold: it gave Ok 2` |
| `(f not called)` when f was called | `PM0502 f was called once, with (1); the claim says it was not called` |
| a call that can't be bound | `PM0503 Map has no overload taking (lambda, int); it has Map(Func<T, TOut>)` |
| a type that can't be inferred | `PM0504 can't tell the type of 'x' in x => x; give the input a typed value` |

**Proven by:**

- Parity with Resultful's 1169 claim lines, counted line for line. Every line holds after the agreed rewrite (see
  the questions), and a set of deliberately broken lines fails with readable messages.
- Coverage and scenarios, as for every slice.

**Not in this slice:** AOT, because this slice is test-time only.

---

## 6. Diffra rule vocabulary

**Ships:** the closed vocabulary Diffra's YAML uses (`above 0`, `delta above 5pct`, `accepted -> rejected`). It
compiles to slice 1 and 4 trees and runs on the Closed evaluator.

**Proven by:**

- Vocabulary scenarios.
- An untrusted-input failure suite: hostile sizes, nesting, costly rules and unknown words, each failing with a
  message that names the YAML key.

**Waits for:** a short design note from the Diffra side on its exact vocabulary.
