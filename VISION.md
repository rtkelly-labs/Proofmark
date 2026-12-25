# Vision

> Proofmark is an executable specification engine for .NET: one-line claims about your code's behaviour, written beside
> it, run as tests when you build. A claim names a member, runs it on an input and states the outcome; each becomes an
> xUnit test, or a build error that says why it can't, so a library's documentation, examples and tests are the same
> checked thing.

## What a claim is

```text
[1, 2, 3, 4, 5] -- Batch(2) --> [[1, 2], [3, 4], [5]]
```

A claim lives in a doc comment, a `.claims` file or a Gherkin `.feature` file, and every one becomes a test.

| Kind | States | Example |
|---|---|---|
| Example | the exact outcome | `"x" -- Parse() --> throws FormatException` |
| Pattern | the parts that matter | `"a,b" -- Split() --> [_, "b"]` |
| Postcondition | what must hold of the outcome | `xs -- Batch(2) --> r where r.flatten() == xs` |
| Property | what holds for generated inputs | `for xs: list(int), n: int where n > 0` |

## The divide: Proofmark resolves, CEL checks

```text
[1, 2] -- Doubles() --> [1, 2].map(x, x * 2)
└─── Proofmark ───┘     └────── CEL ───────┘
```

- **Proofmark owns the host side:** the inputs, the call, binding, overloads, lambdas and named arguments.
- **CEL owns what is checked:** the outcome is typed when the claim builds and evaluated purely, within bounds.
- **Values cross as CEL values**, so the CEL value model is the contract between the two.

## Principles

- **The expression engine stands alone:** it is strict CEL and knows nothing of Proofmark.
- **One front end, read apart from any language:** a backend binds claims to a language's code, and C# is the reference.
- **Every claim runs:** one that can't is an error at its own line, never a silent skip.
- **Every example in the docs is run by the engine.**
- **Diagnostics explain themselves,** with stable codes and a fix, for people and agents alike.

## Not this

1. **Not a computation language.** The member computes and CEL checks.
2. **Not a CEL superset.** Named arguments and lambdas belong to claims; strict CEL refuses them.
3. **Not a prover.** Proofmark checks claims; proofs stay in Lean or Dafny.
4. **Not a mocking DSL or prose-glue BDD.** `given` states facts, and Gherkin steps are claims, not regex-matched prose.
5. **Not a replacement for doc tests.** A doctest, a rustdoc example or a Go `Example` shows how code is used, in its own
   language; claims stand [beside it](docs/19-prior-art.md) and state the cases.
6. **Not a home for consumer domains.** Proofmark carries no consumer-domain code; hosts bring their own.
