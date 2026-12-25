# AGENTS.md: Proofmark

Proofmark is a .NET library, written in C# and called from C#, for executable specifications and
one-line, machine-checked claims about software behaviour.

## Repository Conventions & Workflow Policy

1. **Squash Merge Only**: All pull requests must be merged into `main` using **Squash and Merge** exclusively.
2. **Delete Branch on Merge**: Feature branches must be automatically deleted immediately upon merge into `main`.
3. **Linear History**: Maintain a strictly linear history. Rebase feature branches onto `main` before merging.
4. **Direct Push Protection**: Direct pushes to `main` are blocked; PR mechanism required (force push allowed).
5. **Local Temp & Worktree Directory**: All temporary files, databases, and worktrees go in `/temp/` (gitignored).
6. **Gitignored Local TODO File**: A gitignored root `TODO.md` tracks local tasks.
7. **Auto-Merge Enabled**: PRs may enable squash auto-merge once required checks pass.
8. **Pinned Action SHAs**: Workflows pin actions by 40-character commit SHA, never mutable tags.
9. **Build Entry Point**: CI is foundations' reusable `dotnet-ci.yml` plus `eng/build.cs` for what it does not cover;
   add targets there instead of standalone scripts.

## What Proofmark is

Proofmark is built in layers over one expression tree:

- **Proofmark.Cel** (`src/Proofmark.Cel`) — strict CEL for .NET (including optionals, timestamps,
  durations, containers and two-variable macros): lexer, parser, printer, checker, composed rules and
  bounded evaluator (`netstandard2.0;net10.0;net11.0`, NativeAOT- and trim-safe). Conformance-tested
  against `cel-expr/cel-conformance` via `git-pins.json`.
- **Proofmark.Claims** (`src/Proofmark.Claims`) — Gherkin parser (conformance-tested against
  `cucumber/gherkin` via `git-pins.json`), one-line claim parser (ASCII `--` / `-->` and Unicode arrows),
  bidirectional claim/Gherkin printer and `SpecParser` (`netstandard2.0;net10.0;net11.0`).
- **Proofmark.Hosting** (`src/Proofmark.Hosting`) — host plugin contract, `HostCatalog` and source-mapped
  `FragmentWriter` (`netstandard2.0;net10.0;net11.0`).
- **Proofmark.Generator & Proofmark.Testing** (`src/Proofmark.Generator`, `src/Proofmark.Testing`) — incremental
  Roslyn source generator (`netstandard2.0`) turning doc and `.claims` file claims into xUnit v3 tests, packed into
  `Proofmark.Testing` (`net10.0;net11.0`) with NativeAOT-safe runtime verdicts, timings and call-recording helpers.
- **Error catalogue** (`docs/12-errors.md`) — every `PMxxxx` code is checked by the test suites.

## Repository layout

- `src/Proofmark.{Cel,Claims,Hosting,Generator,Testing}/` — core libraries (proved by `tests/Skeleton/`,
  `tests/SkeletonCpm/`, `tests/Proofmark.DocTests/`, `samples/` and `realpackages/`), with package validation, `.snupkg` and PublicAPI tracking.
- `src/Proofmark.Tool/` — NativeAOT `proofmark` CLI (`docs/17-cli.md`), `tests/Proofmark.Tool.Tests/`.
- `src/Proofmark.Backends/` — the engine that runs claims against other languages, inside the CLI (`docs/18-backends.md`),
  `tests/Proofmark.Backends.Tests/` over a C# backend process, `tests/Proofmark.KitBackend/`.
- `backends/<language>/` — each language's backend: its library, `kit/` (the conformance kit's code), `example/`, its own
  tests, and `check.txt`, the commands CI runs (`dotnet run eng/build.cs -- --target=Backends --languages=go`).
  Each `example/` has a `tour`, the sample of claims in comments; all of them make the same claims (`Claims/Tours.cs`).
  A language with overloads has an `overloads` too, one name whose comments each run the declaration under them.
  `backends/conformance/` is the kit every backend passes; `backends/example/shop.claims` is the one file every example runs.
- `tests/Proofmark.{Cel,Claims,Hosting,Generator,Regression,Architecture}.Tests/` — xUnit v3 suites
  (unit, CsCheck laws, Verify traces, docs highlighting, ArchUnitNET + Cecil IL guards); `tests/Proofmark.AotSmoke/`.
- `Directory.Build.props` / `.targets` — import foundations' `Common.props`, `Common.Pack.props` and
  `Common.targets`, and hold the coverage ratchet. `src/` adds package settings and `0.0.0-dev`;
  `tests/` imports `Common.Tests.props`, adds `tests/Shared/*.cs` and holds `UsePackedPackage` / `ProofmarkAssets`.
- `paket.dependencies` — packages and the `Build` group of foundations files (`paket-files/`, gitignored).
- `git-pins.json` — deterministic shallow sparse checkouts (`git-deps/`, gitignored) restored by `git-restore.cs`.
- `.copier/*.yml` — Copier answers for foundations' `repo`, `dotnet-solution` and `dotnet-library` templates.
- `eng/build.cs` — Cake.Sdk build script (`#:sdk Cake.Sdk@7.0.0`), isolated from the baseline by `eng/Directory.Build.*`.

## Foundations

Proofmark adopts [rtkelly-labs/foundations](https://github.com/rtkelly-labs/foundations) at one commit,
pinned by full SHA in `paket.dependencies`, `paket.lock`, `.github/workflows/ci.yml` and `.copier/*.yml`.
Bump them together in one PR (`dotnet paket update --group Build`); the `ci` conformance check fails while they disagree.

## Commands

Restore Paket and pinned fixtures before building, one project at a time with `-m:2`:

```bash
dotnet tool restore && dotnet paket restore
dotnet run paket-files/build/github.com/rtkelly-labs/foundations/dotnet/scripts/git-restore.cs -- --manifest git-pins.json
dotnet build src/Proofmark.Cel/Proofmark.Cel.csproj -c Release -m:2
dotnet restore Proofmark.slnx && dotnet format Proofmark.slnx --no-restore --verify-no-changes
dotnet test --project tests/Proofmark.Cel.Tests/Proofmark.Cel.Tests.csproj -c Release --framework net11.0 \
  --coverlet --coverlet-output-format json --coverlet-include '[Proofmark.Cel]*'
dotnet run paket-files/build/github.com/rtkelly-labs/foundations/dotnet/scripts/coverage-floor.cs -- TestResults/coverage.*.json
dotnet run paket-files/build/github.com/rtkelly-labs/foundations/dotnet/scripts/check-conformance.cs -- --require-answers
dotnet run eng/build.cs -- --target=AotSmoke
dotnet run eng/build.cs -- --target=TestPacked
```

CI (`.github/workflows/ci.yml`) calls foundations' `dotnet-ci.yml` and `docs.yml` (strict), runs `packed`,
`smoke`, `skeleton`, `dogfood`, `cultures` and `frameworks` through `eng/build.cs`, and gates in `ci`.
`IL2026` and `IL3050` are errors. Coverage is 100% line and branch across all `src/` assemblies.

## Build and release rules

- Versions are chosen at release time, never committed: source builds are `0.0.0-dev`; `.github/workflows/release.yml`
  takes a manual map of packages and versions (dry run by default) and tags `<package>/v<version>`.
  Add a new package to `.github/release-packages.json`.
- Public API changes are tracked in each `src/` project's `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt`.
- Packages come from Paket, never `PackageReference` versions or `Directory.Packages.props`.
- `src/Proofmark.Cel/BannedSymbols.txt` bans host access (`docs/16-security.md`).
- Suppress analyzer rules only in `.editorconfig` or per project, one entry per rule with its reason; hand-written source never uses `#pragma`.

## Working rules

- Keep commits conventional (`feat:`, `fix:`, `docs:`, `test:`, `chore:`), on a branch rebased onto `main`;
  history stays linear and PRs are squash-merged.
- Keep scratch files, local databases and worktrees in `/temp/`, never in the tree.
- Keep `README.md`, `AGENTS.md` and `CONTRIBUTING.md` truthful. Every docs block runs (`Docs/DocExamples`).
- Run builds and tests one project at a time with `-m:2`; the machine is shared, and GitHub CI runs the full set.
