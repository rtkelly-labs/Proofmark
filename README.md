[![AI Assisted](https://img.shields.io/badge/development-AI%20assisted-792ee5.svg?logo=openai&logoColor=white)](AI_POLICY.md)

<img src="assets/proofmark.svg" alt="Proofmark" width="160" height="160" />

# Proofmark

Proofmark is a .NET library, written in C# and called from C#, for one-line, machine-checked claims
about software behaviour: a small expression language plus an engine.

## Layers

1. **Expressions** — a faithful port of a subset of CEL and a superset. It is a port, not a
   dependency on CEL, and CEL is never part of a name in this repository.
2. **Opt-in Extensions** — lambdas (`x => x + 1`), tagged values (`Ok 1`, `Some 5`, `None`),
   arrow transitions (`pending ──▶ paid`) and quantities (`30s`, `2KB`).
3. **Claims** — `input ── Call(args) ──▶ expected`, for example
   `Ok 1 ── Map(x => x + 1) ──▶ Ok 2`, with stand-in functions that record calls.

## One syntax tree, three evaluators by trust

| Evaluator | Trust level | What it does |
|:--|:--|:--|
| **Reflective** | Trusted code | Binds .NET methods. |
| **Data** | Data only | Evaluates over JSON values. |
| **Closed** | Untrusted input | Runs host functions only, always terminates. |

## Consumers

- **Resultful** — doc-comment claims
- **Diffra** — YAML rule vocabulary
- **Matchmark** — OpenAPI spec rules

## Status

`Proofmark.Cel` is live: a conformance-tested strict CEL lexer, parser, printer, checker, composed
rules and bounded evaluator (`netstandard2.0;net10.0;net11.0`, NativeAOT- and trim-safe), with design
notes ([docs/design/cel.md](docs/design/cel.md)), error catalogue ([docs/errors.md](docs/errors.md)),
architecture guards and NativeAOT smoke checks. Scenarios, hosting and the source generator land in
subsequent PRs. Build settings, analyzers and CI come from the shared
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
