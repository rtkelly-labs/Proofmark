[![AI Assisted](https://img.shields.io/badge/development-AI%20assisted-792ee5.svg?logo=openai&logoColor=white)](AI_POLICY.md)

<img src="assets/proofmark.svg" alt="Proofmark" width="160" height="160" />

# Proofmark

Proofmark is a .NET library, written in C# and called from C#, for one-line, machine-checked claims
about software behaviour: a small expression language plus an engine.

```text
Ok(1) -- Map(x => x + 1) --> Ok(2)
size(items) <= 10 && items.all(i, i > 0)
```

Claim arrows are ASCII: `--` before the call, `-->` before the outcome; a ligature font draws them as arrows. They
count only with spaces around them, since `1--2` is CEL. The Unicode `──` and `──▶` are read too.

## Two front ends over one expression tree

- **Strict CEL** (`Proofmark.Cel`): a hand-written port of CEL, with its optional types (`m.?key.orValue(0)`) but
  without proto messages or cel-go's other extension libraries, proven against the pinned cel-conformance suite (each case it skips listed with a reason) and frozen to CEL. It parses, prints, type-checks against a declared shape and evaluates
  with no side effects: a bounded run that gives a value or an error value. It reads no syntax beyond CEL, so
  `f(a: 1)` and `xs.Map(x => x + 1)` are refused with exact diagnostics. NativeAOT- and trim-safe.
- **The spec surface** (`Proofmark.Scenarios`): one-line claims, `.claims` blocks and Gherkin scenarios, whose
  expressions are strict CEL plus named arguments (`NewPet(name: "Rex")`) and lambdas (`x => x + 1`, `() => Ok`),
  read by `SpecParser` into the same tree.

CEL's typing, operator and macro rules are small composable helpers: the checker composes them with a shape. The
generator binds a doc claim to the member it documents, resolving names only from lambda parameters, the block's
definitions, the member and classes registered with `[assembly: ProofmarkFunctions(typeof(...))]`. It lowers the
claim to C#, leaving generics, overloads and extension methods to C#, and emits an xUnit v3 test. A claim that
can't bind is a PM052x at its doc line, never a compiler error. Proofmark.Cel's own doc claims run this way, against
its packed packages (`tests/Proofmark.DocTests`).

## One syntax tree, three evaluators by trust

| Evaluator | Trust level | What it does |
|:--|:--|:--|
| **Reflective** | Trusted code | Binds .NET methods. |
| **Data** | Data only | Evaluates over JSON values. |
| **Closed** | Untrusted input | Runs host functions only, always terminates. |

## Packages

| Package | What it is |
|---|---|
| `Proofmark.Cel` | strict CEL: tree, lexer, parser, checker and rules, values, bounded evaluator |
| `Proofmark.Scenarios` | the spec surface: `SpecParser`, claim lines and blocks, Gherkin, scenarios as claims |
| `Proofmark.Hosting` | the seam for hosts that keep claims in other documents, with locations mapped back |
| `Proofmark.Testing` | the claim generator and its runtime: install it in a test project, add `<ProofmarkDocProject Include="..\Lib\Lib.csproj" />` beside the `ProjectReference`, and Lib's doc claims run as tests; claims about a package it doesn't own go in `.claims` files (`<ProofmarkClaimsFile>`, [docs/claims-files.md](docs/claims-files.md)) |

[docs/getting-started.md](docs/getting-started.md) adopts Proofmark.Testing in a library step by step: the test
project, central package management, running on Microsoft.Testing.Platform (and what fails on VSTest), registering a
library's tags and projections, and `ProofmarkClaimSeverity` for adopting gradually.

## Consumers

- **Resultful** — doc-comment claims
- **Diffra** — YAML rule vocabulary
- **Matchmark** — OpenAPI spec rules

## Status

`Proofmark.Cel`, `Proofmark.Scenarios`, `Proofmark.Hosting` and `Proofmark.Testing` are live, with design notes
([docs/design/cel.md](docs/design/cel.md)), error catalogue ([docs/errors.md](docs/errors.md)), regression traces,
architecture guards and NativeAOT smoke checks. `Proofmark.Generator` reads the claims in doc comments but **does not
generate tests yet**: a claim in your code is not checked, and no warning says so. It is not published as a package.
Build settings, analyzers and CI come from the shared
[foundations](https://github.com/rtkelly-labs/foundations) baseline, pinned by commit.

## Build

The .NET 11 SDK, the .NET 10 runtime and [Paket](https://fsprojects.github.io/Paket/) are required;
Paket restores the shared build files and `git-restore.cs` restores pinned conformance fixtures before
running the suites. `eng/build.cs` and the net10.0 test target run on the .NET 10 runtime.

```bash
dotnet tool restore && dotnet paket restore
dotnet run paket-files/build/github.com/rtkelly-labs/foundations/dotnet/scripts/git-restore.cs -- --manifest git-pins.json
dotnet build src/Proofmark.Cel/Proofmark.Cel.csproj -c Release
dotnet test --project tests/Proofmark.Cel.Tests/Proofmark.Cel.Tests.csproj -c Release
dotnet run eng/build.cs -- --target=AotSmoke
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for the development workflow and [AGENTS.md](AGENTS.md)
for agent guidance.

## 🤖 AI Utilization & Transparency

This project leverages AI-assisted software engineering and agentic workflows for rapid development, test scaffolding, and documentation.

* **Human Accountability:** The maintainer reviews all architecture, code changes, and pull requests, assuming 100% responsibility for the correctness, stability, and security of all merged code.
* **Automated Verification:** All features and contributions are validated by automated test suites and CI pipelines.
* **Community Policy:** For contributor guidelines regarding generative AI tooling, see [**`AI_POLICY.md`**](AI_POLICY.md).
