[![AI Assisted](https://img.shields.io/badge/development-AI%20assisted-792ee5.svg?logo=openai&logoColor=white)](AI_POLICY.md)

<img src="assets/proofmark.svg" alt="Proofmark" width="160" height="160" />

# Proofmark

Proofmark is an executable specification engine for .NET. Declarative, type-checked claims about software
behaviour become xUnit v3 tests, fakes and verifiable contracts, so the spec documents behaviour better than the
implementation does.

```text
Ok(1) ── Map(x => x + 1) ──▶ Ok(2)
size(items) <= 10 && items.all(i, i > 0)
```

## Strict CEL

`Proofmark.Cel` is a hand-written port of a subset of CEL, proven against a vendored cel-conformance subset and
frozen to CEL. It parses, prints, type-checks against a declared shape and evaluates with no side effects: a bounded
run that gives a value or an error value. It reads no syntax beyond CEL, so `f(a: 1)` and `xs.Map(x => x + 1)` are
refused with exact diagnostics. NativeAOT- and trim-safe.

CEL's typing, operator and macro rules are small composable helpers: the checker composes them with a shape, and
the generator's .NET binder will compose them with Roslyn symbols.

## The spec surface

`Proofmark.Scenarios` reads one-line claims, `.claims` blocks and Gherkin scenarios, whose expressions are strict CEL
plus named arguments (`NewPet(name: "Rex")`) and lambdas (`x => x + 1`, `() => Ok`), read by `SpecParser` into the
same tree.

## Planned

- **Consumers** — Resultful (doc-comment claims), Matchmark (OpenAPI rules) and Diffra (YAML rules).

## Status

Core expressions: the lexer, parser, printer, checker and runtime value operations for the
expression subset, tested against a vendored conformance subset. `Proofmark.Hosting` is the seam for hosts that keep
claims in other documents, with locations mapped back to them. Build settings, analyzers and CI
come from the shared [foundations](https://github.com/rtkelly-labs/foundations) baseline, pinned by commit.

## Build

The .NET 11 SDK, the .NET 10 runtime and [Paket](https://fsprojects.github.io/Paket/) are required;
Paket restores the shared build files before anything else can evaluate a project. `eng/build.cs`
and the net10.0 test target run on the .NET 10 runtime.

```bash
dotnet tool restore && dotnet paket restore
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
