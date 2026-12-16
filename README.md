[![AI Assisted](https://img.shields.io/badge/development-AI%20assisted-792ee5.svg?logo=openai&logoColor=white)](AI_POLICY.md)

<img src="assets/proofmark.svg" alt="Proofmark" width="160" height="160" />

# Proofmark

Proofmark is a .NET library, written in C# and called from C#, for one-line, machine-checked claims
about software behaviour: a small expression language plus an engine.

## What exists today

The expressions layer: a faithful port of a subset of CEL, plus named call arguments
(`NewPet(name: "Rex")`) and lambdas (`x => x + 1`, `() => Ok`) as call arguments or a definition's
value. It is a port, not a dependency on CEL, and CEL is never part of a name in this repository.
An expression such as

```text
size(items) <= 10 && items.all(i, i > 0)
```

parses, prints back to the same tree, and type-checks against a declared shape; the runtime value
operations it evaluates with are in place.

## Planned

- **Claims** — `input ── Call(args) ──▶ expected`, with stand-in functions that record calls.
- **Evaluators by trust** — one syntax tree run as Reflective (binds .NET methods), Data (JSON
  values) or Closed (host functions only, always terminates).
- **Consumers** — Resultful (doc-comment claims), Diffra (YAML rules), Matchmark (OpenAPI rules).

## Status

Core expressions: the lexer, parser, printer, checker and runtime value operations for the
expression subset, tested against a vendored conformance subset. Build settings, analyzers and CI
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
