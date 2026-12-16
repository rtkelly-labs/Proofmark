# Scope: what Proofmark is for, and what it refuses

Proofmark checks one-line claims about behaviour: a value, a rule or a call and what it gives. It is not a
language. The risk is drifting into one, one convenient piece of syntax at a time. These rules are there to stop
that.

## The one rule: no syntax of Proofmark's own

1. **Expressions are CEL's.** Every supported CEL expression parses and means exactly what it means in CEL. When
   Proofmark and CEL disagree, Proofmark is wrong.
2. **Extensions add only syntax that CEL rejects, and each one desugars to a call that CEL could already write.**
   The syntax tree has CEL's node kinds plus exactly one more, the lambda:

   ```text
   Ok 1              ──▶  Ok(1)
   30s               ──▶  duration("30s")
   2KB               ──▶  bytesize(2048)
   5pct              ──▶  percent(5)
   pending -> paid   ──▶  transition(pending, paid)    (claims own ──▶; see questions.md #4)
   x => x + 1        ──▶  lambda: the one new node kind, only as a call argument
   ```

   An extension that cannot be written as a CEL call tree is not added.
3. **The grammar is closed and counted.** A test lists every token kind and every node kind. Adding one fails that
   test, and the fix is a change to this plan, not to the test.
4. **Plugins add vocabulary, not grammar.** A domain adds tags, functions, defaults and printing through plain C#.
   It cannot add an operator, a keyword, a literal form or a precedence level.
5. **A claim is a record, not an expression.** `input ── Call(args) ──▶ expected    (f not called)` has fixed
   slots, each filled by an expression. Claims don't nest, compose or bind names beyond a block's `(name = lambda)`
   definitions.

## Never in Proofmark

Each of these is a failure scenario with its own message, so a user who reaches for one is told why it is missing
and what to use instead:

- Statements, assignment, `let`, blocks, sequencing.
- Loops, recursion, user-defined functions. Use `all`, `exists`, `exists_one`, `map` and `filter`.
- Declared types, classes, records and modules. Types come from the host (JSON, .NET or host functions).
- Imports, includes, file or network access, clocks and randomness in the Data and Closed evaluators.
- Mutation. Every value is immutable.
- Exceptions as control flow. Errors are values.
- English-like phrases in expressions (`at most`, `task of`, `seed 10`). Where a consumer needs one, it is a plugin
  tag or function with a call form (see the questions on Resultful's diagram shapes).
- String formatting or templating languages, pattern matching, destructuring and pipelines (`|>`).

## What each consumer gets, and no more

| Consumer | Layer | Evaluator | Trust |
|----------|-------|-----------|-------|
| Matchmark (OpenAPI rules) | expressions | Data | the spec author's |
| Diffra (YAML config) | expressions plus a fixed vocabulary | Closed | untrusted: config changes come in through PRs |
| Resultful (doc claims) | expressions, extensions, claims | Reflective | trusted, test-time only |

A feature no consumer above needs today is not built. "Someone might want it" is not a consumer.
