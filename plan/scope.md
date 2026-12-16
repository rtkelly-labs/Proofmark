# Scope: a verification DSL that is a superset of CEL

Proofmark is a domain-specific language for one job: stating behaviour and checking it. Each statement is a value,
a rule or a call, and what it gives. Proofmark is CEL plus the smallest set of additions that verification needs,
and nothing a general-purpose language has.

The risk is drift. Each convenient form ("just let me name this", "just a loop here") turns the DSL into a
programming language. The rules below exist to stop that, and every one is enforced by a test.

## Rule 1: CEL is the base, unchanged

Every supported CEL expression parses and means exactly what it means in CEL. When Proofmark and CEL disagree,
Proofmark is wrong. The subset grows only when a consumer needs more, and what is left out is listed, never
hidden.

## Rule 2: every addition serves verification

An addition beyond CEL needs a consumer and a verification job:

| Addition | Verification job | Consumer |
|---|---|---|
| Claims `in ── Call(args) ──▶ out` | state what a call gives | Resultful |
| Stand-ins, `(x not called)` | check what was and wasn't called | Resultful |
| Outcomes `throws`, `runs`, `await` | check effects, not just values | Resultful |
| Lambdas `x => …` (claim arguments only) | pass behaviour into the call under test | Resultful |
| Tags `Ok 1`, `Some 5` | write expected values the way the docs print them | Resultful |
| Transitions `a -> b` | state an allowed or forbidden change | Diffra |
| Quantities `30s`, `5pct` | state thresholds | Diffra |

Nothing else is added. "Someone might want it" is not a consumer.

## Rule 3: additions desugar to CEL calls

Each expression-level addition is syntax that CEL rejects, and it desugars to a call tree that CEL could already
write. The tree has CEL's node kinds plus exactly one more, the lambda:

```text
Ok 1              ──▶  Ok(1)
30s               ──▶  duration('30s')
5pct              ──▶  percent(5)
a -> b            ──▶  transition(a, b)
x => x + 1        ──▶  lambda: the one new node kind, only as a claim's call argument
```

Claims are not expressions. A claim is a record with fixed slots (inputs, call, outcome, notes), and each slot is
filled by an expression. Claims don't nest, compose or bind names beyond a block's `(name = lambda)` definitions.

## Rule 4: the grammar is closed and counted

A test lists every token kind, node kind, claim slot and outcome form. Adding one fails that test, and the fix is a
change to this plan, not to the test. Plugins add vocabulary (tags, functions, printers) through plain C#. They
never add an operator, keyword, literal form, unit or precedence level, and the plugin API has no way to do so.

## Never in Proofmark

These are what a user most often reaches for. Each one has a failure scenario and message in slice 1 or slice 4
that says why it is missing and what to write instead.

| Reached for | Instead |
|---|---|
| assignment, `let`, `var`, statements `a; b` | write the value where it is used |
| loops (`for`, `while`), recursion | `all`, `exists`, `exists_one`, `map`, `filter` |
| user-defined functions (`function`, `return`) | the host supplies functions; a claim block may define `(name = lambda)` |
| `if`/`else` | `c ? a : b` |
| `import`, `package`, `namespace` | the host decides what is in scope |
| pipelines `\|>` | call the function |
| lambdas in rules | the macro form `xs.map(x, …)` |

These are not in Proofmark, and are never added:

- declared types, classes and modules;
- mutation;
- exceptions as control flow;
- clocks, randomness and I/O in the Data and Closed evaluators;
- templating;
- pattern matching and destructuring;
- English-like phrases in expressions.

There is no syntax to reach these, so CEL's own parse errors cover them.

## Who gets what

| Consumer | Uses | Evaluator | Trust |
|---|---|---|---|
| Matchmark (OpenAPI rules) | the CEL subset only | Data | the spec author's |
| Diffra (YAML config) | the CEL subset, transitions and quantities | Closed | untrusted: config changes arrive in PRs |
| Resultful (doc claims) | the CEL subset, claims, lambdas and tags | Reflective | trusted, test time only |
