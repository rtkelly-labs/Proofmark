[![AI Assisted](https://img.shields.io/badge/development-AI%20assisted-792ee5.svg?logo=openai&logoColor=white)](AI_POLICY.md)

<img src="assets/proofmark.svg" alt="Proofmark" width="160" height="160" />

# Proofmark

Proofmark is an executable specification engine for .NET: one-line claims about your code's behaviour, written beside
it, run as tests when you build. A claim names a member, runs it on an input and states the outcome; each becomes an
xUnit test, or a build error that says why it can't, so a library's documentation, examples and tests are the same
checked thing. [VISION.md](VISION.md) says what it is for.

```csharp
using System.Linq;

namespace Shop;

public static partial class Cart
{
    /// <code>[1, 2, 3] -- Total() --> 6</code>
    public static int Total(int[] prices) => prices.Sum();
}
```

A rule is CEL, `size(items) <= 10 && items.all(i, i > 0)`. Claim arrows are ASCII: `--` before the call, `-->` before
the outcome, with spaces around them, since `1--2` is CEL; the Unicode `──` and `──▶` are read too. The
[overview](docs/01-overview.md) shows each kind of claim.

## Two front ends over one expression tree

- **Strict CEL** (`Proofmark.Cel`): a hand-written port of CEL, with its optional types (`m.?key.orValue(0)`) but
  without proto messages or cel-go's other extension libraries, proven against the pinned cel-conformance suite (each case it skips listed with a reason) and frozen to CEL. It parses, prints, type-checks against a declared shape and evaluates
  with no side effects: a bounded run that gives a value or an error value. It reads no syntax beyond CEL, so
  `f(a: 1)` and `xs.Map(x => x + 1)` are refused with exact diagnostics. NativeAOT- and trim-safe.
- **The spec surface** (`Proofmark.Claims`): one-line claims, `.claims` blocks and Gherkin scenarios, whose
  expressions are strict CEL plus named arguments (`NewPet(name: "Rex")`) and lambdas (`x => x + 1`, `() => Ok`),
  read by `SpecParser` into the same tree.

CEL's typing, operator and macro rules are small composable helpers: the checker composes them with a shape. The
generator binds a doc claim to the member it documents, resolving names only from lambda parameters, the block's
definitions, the member and classes registered with `[assembly: ProofmarkFunctions(typeof(...))]`. It lowers the
claim to C#, leaving generics, overloads and extension methods to C#, and emits an xUnit v3 test. A claim that
can't bind is a PM052x or PM053x at its doc line, never a compiler error. Proofmark.Cel's own doc claims run this way, against
its packed packages (`tests/Proofmark.DocTests`).

## Samples

[samples/](samples/README.md) holds small libraries whose doc claims run through the packed `Proofmark.Testing`, as
yours would: [Orders](samples/Orders/README.md) (a lifecycle with refusals), [Money](samples/Money/README.md)
(a value type), [Slugs](samples/Slugs/README.md) (strings), [Retry](samples/Retry/README.md) (backoff and
stand-ins, async included), [Durations](samples/Durations/README.md) (a parser returning a result) and
[Linq](samples/Linq/README.md) (System.Linq checked against CEL's macros). A claim the engine can't run yet stays in
the doc in a pending block, counted with its code in the samples' scoreboard.

## Packages

| Package | What it is |
|---|---|
| `Proofmark.Cel` | strict CEL: tree, lexer, parser, checker and rules, values, bounded evaluator |
| `Proofmark.Claims` | the spec surface: `SpecParser`, claim lines and blocks, Gherkin, scenarios as claims |
| `Proofmark.Hosting` | the seam for hosts that keep claims in other documents, with locations mapped back |
| `Proofmark.Testing` | the claim generator and its runtime: install it in a test project, add `<ProofmarkDocProject Include="..\Lib\Lib.csproj" />` beside the `ProjectReference`, and Lib's doc claims run as tests; claims about a package it doesn't own go in `.claims` files (`<ProofmarkClaimsFile>`, [docs/04-claims-files.md](docs/04-claims-files.md)) |

The `proofmark` command line ([docs/17-cli.md](docs/17-cli.md)) checks a project's claims from a terminal or CI. It also
runs claims against Python, JavaScript, TypeScript, Java, Go, Rust, C, C++, PHP and Ruby, through a backend in each
([docs/18-backends.md](docs/18-backends.md)), and experimentally against Blood.

[docs/02-getting-started.md](docs/02-getting-started.md) adopts Proofmark.Testing in a library step by step: the test
project, central package management, running on Microsoft.Testing.Platform (and what fails on VSTest), registering a
library's tags and projections, and `ProofmarkClaimSeverity` for adopting gradually.

Build settings, analyzers and CI come from the shared [foundations](https://github.com/rtkelly-labs/foundations)
baseline, pinned by commit.

Real libraries are a regression suite beside the samples: [`realpackages/`](realpackages/README.md) runs each one's
claims through the packed `Proofmark.Testing` against a per-package scoreboard: its doc claims at a pinned commit, or
`.claims` files about a pinned package version.
Resultful at `6d71010` runs 395 of its 1,169 claim lines as tests, 389 passing. NodaTime 3.3.7 is the second: 2,749
claims from its own tests, in `.claims` files one per type or text pattern, 2,747 passing. MoreLINQ 4.4.0 is the third:
192 claims from its tests of 26 operators, 159 passing.

## Build

The .NET 11 SDK, the .NET 10 runtime and [Paket](https://fsprojects.github.io/Paket/) are required;
Paket restores the shared build files and `git-restore.cs` restores pinned conformance fixtures before
running the suites. `eng/build.cs` and the net10.0 test target run on the .NET 10 runtime.

[AGENTS.md](AGENTS.md) lists the build and test commands, and `.github/workflows/ci.yml` runs them.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the development workflow and [AGENTS.md](AGENTS.md)
for agent guidance.

## 🤖 AI Utilization & Transparency

This project leverages AI-assisted software engineering and agentic workflows for rapid development, test scaffolding, and documentation.

* **Human Accountability:** The maintainer reviews all architecture, code changes, and pull requests, assuming 100% responsibility for the correctness, stability, and security of all merged code.
* **Automated Verification:** All features and contributions are validated by automated test suites and CI pipelines.
* **Community Policy:** For contributor guidelines regarding generative AI tooling, see [**`AI_POLICY.md`**](AI_POLICY.md).
