# Vision

*Proofmark*: one-line claims about your code's behaviour, written beside it, run as tests when you build. A claim
names a member, runs it on an input and states the outcome; each becomes an xUnit test, or a build error that says why
it can't, so a library's documentation, examples and tests are the same checked thing.

What the project is for, and the ideas it rests on. The [README](README.md) covers the packages, and the
[overview](docs/01-overview.md) shows each kind of claim, every example run by the engine.

## The problem

A library describes its behaviour three times, and the three drift apart:

- **The docs** say what a member does, in prose nothing checks.
- **The examples** show it, and stop compiling quietly.
- **The tests** check it, inside setup that hides what is being claimed.

## What a claim is

```text
[1, 2, 3, 4, 5] -- Batch(2) --> [[1, 2], [3, 4], [5]]
```

Inputs, then the call, then the outcome. A claim lives in a doc comment, beside the member it describes, or in a
`.claims` file for a package you don't own. The build binds it to the member and runs it.

| Kind | States | Example |
|---|---|---|
| Example | the exact outcome | `"x" -- Parse() --> throws FormatException` |
| Pattern | only the parts that matter | `"a,b" -- Split() --> [_, "b"]` |

Postconditions (what must hold of any outcome) and properties (what holds for generated inputs) are the other two
kinds, and are not built.

## The divide: Proofmark resolves, CEL checks

- **Proofmark owns the host side:** the inputs, the call and its arguments, binding and overloads, lambdas, named
  arguments, headers and definitions. Its syntax is made for reading claims.
- **CEL owns what is checked:** an outcome is a [CEL](https://cel.dev) expression, typed when the claim builds and
  evaluated without side effects, within bounds.
- **Values cross by projection:** what the member gives is compared as a CEL value, so the CEL value model is the
  contract between the two.

## Two products

| | Proofmark | The CEL engine (`Proofmark.Cel`) |
|---|---|---|
| Job | claims to tests and verified docs | a standalone, conformance-proven CEL for .NET |
| Knows about the other | uses the engine through its public API | nothing about Proofmark |
| Extends by | registered functions, hosts, fakes | nothing beyond CEL |
| Used by | library authors, and agents through `PMxxxx` diagnostics | Proofmark, and any .NET host that evaluates rules |

## How it is built

- `Proofmark.Claims` reads claim lines, `.claims` files and Gherkin into claims.
- `Proofmark.Cel` parses, type-checks and evaluates strict CEL, NativeAOT- and trim-safe, proven against the
  cel-conformance suite.
- The generator, shipped in `Proofmark.Testing`, binds each claim through Roslyn and emits an xUnit v3 test; a claim
  that can't bind is a diagnostic at its own line.
- `Proofmark.Hosting` lets another file format carry claims, with each location mapped back to it.
- The docs are claims too: every example on the pages runs, and one that stops holding fails a test.

## Principles

1. **A claim reads as one line.** Inputs, a call, an outcome; anything the build can infer is left out.
2. **Every claim runs.** One that can't is a build error at its line, never a silent skip.
3. **Explicit over magic.** A name resolves only from the member, the block's definitions, lambda parameters and
   registered functions.
4. **Errors are exact.** Each diagnostic has a stable `PMxxxx` code and says how to fix it, for people and agents alike.
5. **The engine is strict.** `Proofmark.Cel` is CEL as specified; Proofmark's syntax stays in Proofmark.

## Not this

1. **Not a computation language.** The member computes and CEL checks.
2. **Not a CEL superset.** Named arguments and lambdas belong to claims; strict CEL refuses them.
3. **Not a prover.** Proofmark checks claims; proofs stay in Lean or Dafny.
4. **Not a mocking DSL or prose-glue BDD.** `given` states facts, and Gherkin steps are claims, not regex-matched prose.
5. **Not a home for consumer domains.** No OpenAPI or YAML in `src/`: consumers own their hosts.
