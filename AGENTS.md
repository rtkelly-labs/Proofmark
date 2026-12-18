# AGENTS.md: Proofmark

Proofmark is an executable specification engine for .NET: declarative, type-checked claims about software
behaviour become tests, fakes and verifiable contracts, so the spec documents behaviour better than the code.
Purpose and scope rulings live in the owner's vault (`Projects/Proofmark/Purpose.md`, `Decision Log.md`); they win.

## Repository Conventions & Workflow Policy

1. **Squash Merge Only**: Pull requests are squash-merged into `main`.
2. **Delete Branch on Merge**: Feature branches are deleted on merge.
3. **Linear History**: Keep history linear; rebase onto `main` before merging.
4. **Direct Push Protection**: Direct pushes to `main` are blocked; PR mechanism required (force push allowed).
5. **Local Temp & Worktree Directory**: All temporary files, databases, and worktrees go in `/temp/` (gitignored).
6. **Gitignored Local TODO File**: A gitignored root `TODO.md` tracks local tasks.
7. **Auto-Merge Enabled**: PRs may enable squash auto-merge once required checks pass.
8. **Pinned Action SHAs**: Workflows pin actions by 40-character commit SHA, never mutable tags.
9. **Build Entry Point**: CI is foundations' reusable `dotnet-ci.yml` plus `eng/build.cs` for what it does not cover
   (AOT smoke, pack, packed tests, release); add targets there instead of standalone scripts.

## What Proofmark is

One expression tree (`Expr`, in `Proofmark.Cel`) has two front ends that never mix:

1. **Strict CEL** — `Proofmark.Cel`'s `Parser`, a hand-written, proto-free port of CEL, frozen to
   CEL: cel-conformance is authoritative, and named arguments and lambdas are refused (PM0409, PM0410).
2. **Spec surface** — `Proofmark.Scenarios.SpecParser`, for one-line claims (`Ok(1) -- Map(x => x + 1) --> Ok(2)`)
   and Gherkin steps: strict CEL plus the `SpecForm`s (named arguments, lambdas, zero-argument and definition
   lambdas). New forms follow Purpose's admission policy and are counted in `GrammarInventory`. Plugins add vocabulary (functions, tags, hosts, shapes, fakes), never syntax.

The `Checker` composes the pure-CEL `TypeRules`, `OperatorRules` and `MacroRules` with an `IShape`; the Roslyn binder
will compose them with .NET symbols. `Evaluator.Evaluate` is bounded and returns a
value or an error value.

## Repository layout

- `src/Proofmark.Cel/` — the exported strict-CEL package (`netstandard2.0;net10.0;net11.0`): tree, lexer, parser,
  checker and rules, values, evaluator; NativeAOT- and trim-friendly. Its spec mode is internal, for
  `Proofmark.Scenarios`, released with it (`coupled_with`).
- `src/Proofmark.Scenarios/` — the spec surface (`netstandard2.0;net10.0;net11.0`, for the generator): `SpecParser`, a
  Gherkin parser (Cucumber-proven), `ClaimParser`, `ScenarioParser` (scenarios as claims) and `ClaimPrinter`; its
  codes (PM0510–0511, PM06xx) in `docs/12-errors.md`.
- `src/Proofmark.Generator/` — doc and `.claims` file claims to xUnit v3 tests (PM052x–PM053x), packed in
  `src/Proofmark.Testing/` (its runtime); `tests/Skeleton/`, `tests/Proofmark.DocTests/` (dogfood), `samples/` and `realpackages/` prove it.
- `src/Proofmark.Hosting/` — the host seam (`IHost`, `HostCatalog`, PM09xx; source maps to the host's file).
- `src/Proofmark.Tool/` — the `proofmark` CLI (docs/17-cli.md): NativeAOT, binds through `dotnet build`, never Roslyn
  in-process; `tests/Proofmark.Tool.Tests/`, its transcripts the page's examples; AotSmoke publishes it.
- `tests/Proofmark.Cel.Tests/` (conformance; the mode-marked `ExpressionModes`),
  `tests/Proofmark.Generator.Tests/` (Resultful parity); `tests/Proofmark.AotSmoke/`; `benchmarks/` (`benchmarks.yml`).
- `tests/Proofmark.Regression.Tests/` — `Cases/` traced to Verify snapshots; catalogue and API gates.
- `tests/Proofmark.Architecture.Tests/` — ArchUnitNET/IL rules: layers, cycles, grants, static state, cached models.
- `tests/*/stryker-*.json` — Stryker.NET configs (nightly `mutation.yml`); `tests/Proofmark.Fuzz/` (SharpFuzz); `security.yml`.
- `Directory.Build.props` / `.targets` — import foundations' `Common.props`, `Common.Pack.props` and
  `Common.targets`, and hold the coverage ratchet. `src/` adds package settings and the `0.0.0-dev` version;
  `tests/` imports `Common.Tests.props` and holds the `UsePackedPackage` switch.
- `paket.dependencies` — packages (Main group for net11.0, `Net10` group mirroring it for net10.0, `NetStandard`
  analyzers for netstandard2.0) and the
  `Build` group of foundations files, restored into gitignored `paket-files/`. Each project lists its packages
  in `paket.references`.
- `.copier/*.yml` — Copier answers for foundations' `repo`, `dotnet-solution` and `dotnet-library` templates.
- `eng/build.cs` — Cake.Sdk build script (`#:sdk Cake.Sdk@7.0.0`), isolated from the baseline by `eng/Directory.Build.*`.

## Foundations

Proofmark adopts [rtkelly-labs/foundations](https://github.com/rtkelly-labs/foundations) at one commit,
pinned by full SHA in `paket.dependencies`, `paket.lock`, the `uses:` refs in `.github/workflows/ci.yml`
and `foundations_sha` in `.copier/*.yml`. Bump them together in one pull request (`dotnet paket update
--group Build`); the `ci` job's conformance check fails while they disagree. Keep the `Net10` group's
packages and versions equal to the Main group's: a new package goes in both groups of `paket.dependencies`
and under a `group Net10` line in each `paket.references`, or net10.0 silently builds without it.

## Commands

Restore Paket first, then build one project at a time:

```bash
dotnet tool restore && dotnet paket restore
dotnet build src/Proofmark.Cel/Proofmark.Cel.csproj -c Release -m:2
dotnet restore Proofmark.slnx && dotnet format Proofmark.slnx --no-restore --verify-no-changes
dotnet test --project tests/Proofmark.Cel.Tests/Proofmark.Cel.Tests.csproj -c Release --framework net11.0 \
  --coverlet --coverlet-output-format json --coverlet-include '[Proofmark.Cel]*'
dotnet run paket-files/build/rtkelly-labs/foundations/dotnet/scripts/coverage-floor.cs -- TestResults/coverage.*.json
dotnet run paket-files/build/rtkelly-labs/foundations/dotnet/scripts/check-conformance.cs -- --require-answers
dotnet run eng/build.cs -- --target=AotSmoke     # NativeAOT smoke on net10.0 and net11.0
dotnet run eng/build.cs -- --target=Pack
dotnet run eng/build.cs -- --target=TestPacked   # suites and AOT smoke against the packed packages
dotnet run eng/build.cs -- --target=Benchmarks --smoke=true   # full runs in CI
```

CI (`.github/workflows/ci.yml`) calls foundations' `dotnet-ci.yml` (analyze, format, tests, coverage
ratchet) and `docs.yml` (strict), runs `packed` and `smoke` through `eng/build.cs`, and gates everything
in the aggregate `ci` job. `IL2026` and `IL3050` warnings are errors, so keep reflection out of AOT paths.
Coverage is 100% line and branch on every `[Proofmark*]` assembly and target; `CoverageFloor` and `CoverageTarget` are 100.

## Build and release rules

- Versions are chosen at release time, never committed: source builds are `0.0.0-dev`; `.github/workflows/release.yml`
  takes a manual map of packages and versions (dry run by default) and tags each `<package>/v<version>`.
  Add a new package to `.github/release-packages.json`.
- Public API changes are tracked with `Microsoft.CodeAnalysis.PublicApiAnalyzers`; keep the
  `src/Proofmark.Cel/PublicAPI.Shipped.txt` / `src/Proofmark.Cel/PublicAPI.Unshipped.txt` pair, and each other src project's
  own pair, up to date.
- Packages come from Paket, never `PackageReference` versions or `Directory.Packages.props`. A build-time-only
  package goes in `PaketPrivatePackages` (`Directory.Build.targets`) so it never becomes a package dependency.
- The foundations baseline bans APIs (`BannedSymbols.txt`); `src/Proofmark.Cel/BannedSymbols.txt` bans host access
  (`docs/16-security.md`).
- Suppress analyzer rules in `.editorconfig` or per project, one entry per rule with its reason; hand-written source never uses `#pragma`.

## Working rules

- Keep commits conventional (`feat:`, `fix:`, `docs:`, `test:`, `chore:`).
- Keep `README.md`, `AGENTS.md` and `CONTRIBUTING.md` truthful. Every docs block runs (`Docs/DocExamples`).
- The parser is hand-written: add no parser dependency. Conformance data in
  `tests/Proofmark.Cel.Tests/Conformance/testdata` is vendored verbatim (Apache-2.0); each skip in `skips.txt`
  has a reason.
- Build and test one project at a time with `-m:2`; GitHub CI runs the full set.
