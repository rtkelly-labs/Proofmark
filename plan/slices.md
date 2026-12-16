# Slices

Each slice is one PR, on the real previous branch. Every slice ships:

- its suites, as listed below;
- PublicAPI.Unshipped.txt entries;
- 100% line and branch coverage;
- AOT smoke for any new AOT-safe entry point;
- docs with house-notation examples.

A suite is one cohesive xUnit v3 file. Its **rules** are the behaviours it guarantees. Each rule has scenarios, and
each failure row pins the exact message ([testing.md](testing.md)). Error codes are indicative.

## Which extension runs where

Everything a consumer doesn't need is refused, with a message. This table is itself a suite
(`ExtensionReach.cs`): every cell marked "refused" is a failure scenario.

| | Data (Matchmark) | Closed (Diffra) | Reflective (Resultful claims) |
|---|---|---|---|
| CEL subset | yes | yes | yes |
| Lambdas `x => …` | refused: use `map(x, …)` | refused: use `map(x, …)` | yes, as call arguments |
| Tags `Ok 1` | refused | refused | yes |
| Transitions `a -> b` | refused | yes | refused |
| Quantities `30s`, `5pct` | refused | yes | refused |
| Claims | refused | refused | yes |

---

## 1. Syntax tree, lexer and Pratt parser

**Ships:**

- An immutable tree with only CEL's node kinds.
- A lexer that covers CEL's lexis.
- A Pratt parser and a printer.
- CEL macros, recognised at parse time.
- `Parse` returns a tree or diagnostics, and never throws.

**Suites:**

- `Literals.cs`. Rules:
  - Every CEL literal form lexes to its value: int, hex, uint `2u`, double, exponent, the four string quotings,
    raw `r''`, bytes `b''`, every escape, bool and null.
  - A literal out of range is an error, not a wrap.
- `Precedence.cs`. Rule: every pair of operators nests as CEL nests them.
  `1 + 2 * 3 ──▶ (1 + (2 * 3))` and `a || b && c ──▶ (a || (b && c))`. The ternary is right-associative.
- `Selectors.cs`. Rules:
  - Select, index and receiver calls chain left to right.
  - Reserved words can be receiver calls (`a.package()`) but cannot be identifiers.
- `Macros.cs`. Rules:
  - `has`, `all`, `exists`, `exists_one`, `map` (two and three arguments) and `filter` become comprehension
    nodes.
  - A macro with the wrong argument shape is an error that names the expected shape.
- `Printing.cs`. Rule: printing a tree and parsing the result gives the same tree (CsCheck law, over generated
  trees).
- `GrammarInventory.cs`. Rule: the token kinds and node kinds are exactly the listed sets.
- `ParseErrors.cs`. Rule: every bad input gives one diagnostic, with a caret, from the table below.

| Input | Message |
|---|---|
| `1 +` | `PM0103 expected a value after '+', but the expression ended` |
| `(1 + 2` | `PM0104 '(' at 1:1 is never closed; expected ')'` |
| `'abc` | `PM0105 this string is never closed; a string ends on its own line unless written ''' or """` |
| `'\q'` | `PM0106 '\q' is not an escape; the escapes are \n \t \\ \' \" \xHH \uHHHH and their kin` |
| `99999999999999999999` | `PM0107 99999999999999999999 is too big for an int; the largest is 9223372036854775807` |
| `a = 1` | `PM0110 Proofmark has no assignment; did you mean '=='?` |
| `for`, `while`, `loop` | `PM0111 'for' is reserved: Proofmark has no loops; use all(), exists(), map() or filter()` |
| `let`, `var`, `const` | `PM0112 'let' is reserved: Proofmark has no variables; write the value where it is used` |
| `function`, `return` | `PM0113 'function' is reserved: Proofmark has no user-defined functions; the host supplies them` |
| `import`, `package`, `namespace` | `PM0114 'import' is reserved: an expression stands alone and imports nothing` |
| `if`, `else` | `PM0115 'if' is reserved: write a conditional as c ? a : b` |
| `a; b` | `PM0116 Proofmark has no statements; an expression is one value` |
| `x \|> f` | `PM0117 '\|>' is not an operator; call the function: f(x)` |
| `x.map(y, y + 1).all(…` with nesting past 32 | `PM0120 the expression nests deeper than 32 levels` |
| over 4,096 characters | `PM0121 the expression is longer than the limit of 4,096 characters` |
| `a.map(1, 2)` | `PM0122 map() takes a variable name first, as in xs.map(x, x * 2)` |

**Proven by:**

- The suites above.
- The cel-conformance `parse` file: every case must parse. Its values are checked in slice 2.

---

## 2. Checker and Data evaluator over JSON

**Ships:**

- A type checker that runs before evaluation.
- CEL's value model.
- The Data evaluator over `System.Text.Json`.
- Errors as values.
- The standard functions in Kubernetes validation rules.

**Suites:**

- `Arithmetic.cs`. Rules:
  - int and uint overflow is an error; double follows IEEE.
  - Division and modulo by zero are errors.
  - Mixed int/double literals are a check error, not a coercion.
- `Equality.cs`. Rules:
  - Equality is heterogeneous across numbers at runtime, on dyn values: `self.count == 1` is true when `count` is
    1.0.
  - Mixed literal types are a check error, as in cel-conformance's checked cases. This rule is pinned by
    scenarios on both sides.
- `Logic.cs`. Rules:
  - `&&` and `||` absorb runtime errors in either order (law).
  - Check errors are never absorbed.
  - The ternary evaluates only the chosen branch.
- `Strings.cs`. Rules:
  - `size` counts code points.
  - `contains`, `startsWith` and `endsWith` are ordinal.
  - `matches` finds a substring unless the pattern is anchored.
- `Regex.cs`. A spike, and the first PR of the slice. It decides whether .NET's non-backtracking engine with a
  translation layer gives RE2 meaning for the patterns Kubernetes rules use. The result is a checked-in list of
  syntax differences; every pattern on that list is refused with `PM0209`.
- `Lists.cs` and `Maps.cs`. Rules:
  - `in`, index, `size` and concatenation work on lists and maps.
  - An index outside the list and a missing map key are errors that name the index or key.
- `Macros.cs`. Rule: comprehensions over lists and maps, nested, with errors absorbed as in CEL.
- `Time.cs`. Rule: timestamp and duration construction, arithmetic, comparison and selectors, all in UTC. The
  timezone selectors are left out, and the skip list says so.
- `JsonBinding.cs`. Rules:
  - Declared types come from the host. An undeclared JSON number is a double, as in CEL's JSON mapping.
  - A missing field is an error; `has()` tests for it.
- `Conformance.cs`. Runs the vendored subset.
- `EvaluationErrors.cs`. Rule: every runtime and check failure gives a value from the table below, and none is
  thrown.

| Input | Message |
|---|---|
| `self.missing` (declared schema) | `PM0201 'self' has no field 'missing'; its fields are: total, items` (lists the first 10 fields, then "and N more") |
| `self.missing` (dyn JSON) | `PM0201 'self' has no field 'missing'` |
| `'a' + 1` | `PM0202 '+' can't add a string and an int; convert one with string() or int()` |
| `1 == 1.0` | `PM0208 '==' compares an int with a double; write 1.0 == 1.0, or convert with double()` |
| `1 / 0` | `PM0203 division by zero` |
| `9223372036854775807 + 1` | `PM0204 int overflow: the result is outside the 64-bit range` |
| `size(1)` | `PM0205 size() takes a string, bytes, list or map, not an int` |
| `'x'.matches('(a')` | `PM0206 '(a' is not a valid pattern: '(' at 1 is never closed` |
| `'x'.matches('(?=a)')` | `PM0209 '(?=' is not supported in patterns: lookahead is not in RE2` |
| `nope` | `PM0207 'nope' is not declared; the declared variables are: self` |
| `[1][5]` | `PM0210 index 5 is outside the list, which has 1 item` |
| `{'a': 1}['b']` | `PM0211 the map has no key 'b'` |

**Proven by:**

- The suites above.
- The cel-conformance subset at `cel-expr/cel-conformance@52622f3`, with a checked-in skip list that gives a reason
  for each entry. A skipped case that starts passing fails the build.
- Matchmark's rule tests, ported as scenarios. Where Matchmark differs from CEL, Proofmark follows CEL and lists the
  difference. Matchmark:
  - evaluates both sides of `&&`/`||` and throws on an error;
  - keeps decimal numbers;
  - has no `in` over maps;
  - evaluates while it parses.
- AOT smoke: parse, check and evaluate one rule, and print one error.

---

## 3. Closed evaluator

**Ships:**

- An entry point with only host-registered functions and declared variables. No reflection, clock, I/O or
  environment.
- A static cost estimate before running.
- A runtime cost counter.
- Limits the host can lower but never raise past a ceiling.

**Suites:**

- `ClosedFunctions.cs`. Rules:
  - Only registered functions resolve.
  - A host function's error comes back as a value with the host's message.
  - A host function that throws becomes `PM0305`, and nothing escapes.
- `Cost.cs`. Rules:
  - The static estimate is an upper bound on actual cost (law).
  - A rule over the limit is refused before running.
  - Runtime cost stops evaluation exactly at the limit.
- `Termination.cs`. Rule: every generated expression finishes within its limit, or fails with PM0301 or PM0302
  (CsCheck law).
- `HostileInput.cs`. Rules: each of these fails fast with its message:
  - deep nesting;
  - long input;
  - huge list literals;
  - repeated string doubling (`s + s + s…`);
  - nested comprehensions;
  - large regex patterns.
- `Boundary.cs`. Rule: the Closed entry point's assembly does not reference `System.Reflection.Emit`,
  `System.Linq.Expressions` or the Reflective assembly. This is checked over the IL references.

| Input | Message |
|---|---|
| a rule estimated over the limit | `PM0301 this rule may cost up to 1,048,576, over the limit of 10,000; the costliest part is xs.map(x, ys.map(…))` |
| runtime over budget | `PM0302 evaluation stopped at the cost limit of 10,000` |
| `s.matches(p)` | `PM0303 in a closed rule the pattern for matches() must be a literal string` |
| `nope(1)` | `PM0304 'nope' is not a function here; the functions are: above, below, delta` (first 10, then "and N more") |
| a host function throws | `PM0305 the host function 'delta' failed: <its message>` |
| `x => x` | `PM0408 lambdas are only for claims; in a rule write xs.map(x, …)` |

**Proven by:** the suites above and AOT smoke.

---

## 4. Extensions

**Ships:** lambdas, tags, transitions and quantities. Each is opt-in, only where the reach table allows it, and
desugars as shown in [scope.md](scope.md). Plugins register tags, functions and printers. Units are a fixed list
(see question 5).

**Suites:**

- `Desugaring.cs`. Rule: each form gives exactly its CEL call tree. `Ok 1 ──▶ Ok(1)`, `30s ──▶ duration('30s')`,
  `5pct ──▶ percent(5)`, `a -> b ──▶ transition(a, b)`.
- `ExtensionsPreserveMeaning.cs`. Rule: every conformance expression parses to the same tree with each extension on
  and off (law).
- `ExtensionReach.cs`. Rule: every cell refused in the reach table gives its message.
- `Plugins.cs`. Rules:
  - A plugin can add tags, functions and printers.
  - It cannot add operators, keywords, literal forms or units. There is no such API, and a test enumerates the
    plugin surface.

| Input | Message |
|---|---|
| `5%` where quantities are on | `PM0401 '%' is remainder; for a percentage write 5pct` |
| `Fail ["x"]` | `PM0402 'Fail [...]' already means indexing; write Fail(["x"])` |
| `Ok -1` | `PM0403 'Ok -1' already means subtraction; write Ok(-1)` |
| `30d` | `PM0404 'd' is not a unit; the units are ms, s, m, h, pct` (plus sizes if they're kept) |
| `{name: Rex}` | `PM0405 map keys and values are expressions; write {'name': 'Rex'}` |
| `1h30m` | `PM0406 a quantity is one number and one unit; write 90m` |
| a lambda outside a call | `PM0407 a lambda can only be an argument to a call` |
| `a -> b -> c` | `PM0409 a transition has one arrow; write each step separately` |
| a tag where tags are off | `PM0410 'Ok 1' is a tag, and tags are only for claims` |

---

## 5. Claims and the Reflective evaluator

**Ships:**

- The claim record: inputs, call, outcome and notes, plus the static and conversion forms.
- Outcome forms that belong to the record: a value, `throws Name`, `throws expr`, `expr runs`, `await expr`.
- `(name = lambda)` definitions.
- Stand-ins, with a call recorder.
- Checked `(x not called)` notes.
- The `Proofmark.Reflective` assembly, marked `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`, for test
  time only.

**Suites:**

- `ClaimShape.cs`. Rules:
  - A claim splits into its slots on the top-level `──` and `──▶`, and four or more spaces start a note.
  - A note is either the checked `(x not called)` or prose.
  - A note that looks like a check but isn't one (`(log(1) runs)`) is refused.
- `Outcomes.cs`. Rule: each outcome form holds or fails with its message.
- `StandIns.cs`. Rules:
  - A stand-in records each call and gives a value that names the call.
  - `f(1)` on the expected side matches the recorded call.
  - `(x not called)` is checked.
- `Binding.cs`. Rules:
  - The input goes to the receiver, or to the leading parameters.
  - A named slot `seed: 10` goes to its parameter.
  - A `params` argument list is packed.
  - Generic arguments are inferred from the values.
  - A lambda's return type, task or not, comes from its delegate.
- `Parity.cs`. Rule: every Resultful claim line holds (see question 7). A seeded set of broken lines fails.
- `ClaimErrors.cs`. Covers the table below.

| Input | Message |
|---|---|
| a claim that doesn't hold | `PM0501 Ok 1 ── Map(x => x + 1) ──▶ Ok 3 does not hold: it gave Ok 2` |
| `(f not called)` but f ran | `PM0502 f was called once, with (1); the claim says it was not called` |
| an overload can't be bound | `PM0503 no Map overload takes (a lambda, an int); the overloads take (Func<T, TOut>) and (TOut)` |
| a type can't be inferred | `PM0504 can't tell the type of 'x' in x => x; give the input a typed value` |
| `throws ArgumentException` but nothing thrown | `PM0505 expected ArgumentException, but the call returned Ok 2` |
| a different exception | `PM0506 expected ArgumentException, but it threw InvalidOperationException: "<message>"` |
| `f(1) runs` but f wasn't called | `PM0507 f was never called; the claim says f(1) runs` |
| `(g not called)`, and g is not a stand-in | `PM0508 'g' is not a parameter or stand-in of this claim` |
| a conversion claim on a member that isn't an operator | `PM0509 'input ──▶ expected' is for conversions; ToOption is a method, so write ── ToOption() ──▶` |
| `(log(1) runs)` written as a note | `PM0510 notes are prose or (x not called); move 'log(1) runs' to the outcome` |

Reflective messages may name .NET signatures as C# writes them, because they describe the reader's own code. This
is the only exception to rule 2 in [testing.md](testing.md).

---

## 6. What Diffra needs from Proofmark

Diffra's YAML phrases (`fail: above 0`, `warn: delta above 5pct`, `fail: accepted -> rejected`) are Diffra's
vocabulary, not Proofmark syntax. **Recommendation:** Diffra turns each phrase into an expression
(`value > 0`, `delta > 5pct`, `transition == (accepted -> rejected)`) in its own repo, and Proofmark parses no
English. This slice then ships only what that needs (see question 9):

- the Closed host functions Diffra names;
- diagnostics that carry a host-supplied source name and offset, so a message points at the YAML key.

**Suites:**

- `SourceMapping.cs`. Rule: a diagnostic on a translated expression points at the YAML file, line and key.
- `UntrustedConfig.cs`. Rule: the hostile-input suite from slice 3, run through Diffra's entry point.

| Input | Message |
|---|---|
| `warn: delta above 5` | `diffra.yml:12 warn: PM0411 '5' needs a unit here; did you mean 5pct?` |
| `fail: accepted -> nope` | `diffra.yml:14 fail: PM0412 'nope' is not a state; the states are: accepted, rejected, pending` |
| a rule over cost | `diffra.yml:9 fail: PM0301 …` (slice 3's message, with the key in front) |
