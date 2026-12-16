# AGENTS.md: Proofmark

Proofmark is a .NET library, written in C# and called from C#, for one-line, machine-checked
claims about software behaviour. This repository is at establishment stage: it carries the
project layout, build entry point and checks, with no engine code yet.

## Repository Conventions & Workflow Policy

1. **Squash Merge Only**: All pull requests must be merged into `main` using **Squash and Merge** exclusively.
2. **Delete Branch on Merge**: Feature branches must be automatically deleted immediately upon merge into `main`.
3. **Linear History**: Maintain a strictly linear history. Rebase feature branches onto `main` before merging.
4. **Direct Push Protection**: Direct pushes to `main` are blocked; PR mechanism required (force push allowed).
5. **Local Temp & Worktree Directory**: All temporary files, databases, and worktrees go in `/temp/` (gitignored).
6. **Gitignored Local TODO File**: A root `TODO.md` file MUST exist for local task tracking and be gitignored.
7. **Auto-Merge Enabled**: PRs may enable auto-merge (squash) so they merge automatically once required checks pass.
8. **Pinned Action SHAs**: All GitHub Actions workflows MUST use 40-character commit SHAs instead of mutable tags.
9. **Build Entry Point**: All build, format, test, coverage, pack and AOT orchestration lives in `eng/build.cs`;
   add targets there instead of standalone scripts.

## What Proofmark is

Proofmark has three layers over one syntax tree:

1. **Expressions** — a faithful port of a subset of CEL and a superset. It is a port, not a
   dependency, and CEL must never appear in names in this repository.
2. **Opt-in Extensions** — lambdas (`x => x + 1`), tagged values (`Ok 1`, `Some 5`, `None`),
   arrow transitions (`pending ──▶ paid`) and quantities (`30s`, `2KB`).
3. **Claims** — `input ── Call(args) ──▶ expected`, for example
   `Ok 1 ── Map(x => x + 1) ──▶ Ok 2`, with stand-in functions that record calls.

One syntax tree has three evaluators by trust level: **Reflective** (binds .NET methods),
**Data** (JSON values) and **Closed** (host functions only, always terminates, safe for untrusted input).
Consumers are Resultful (doc-comment claims), Diffra (YAML rule vocabulary) and Matchmark
(OpenAPI spec rules).

## Repository layout

- `src/Proofmark/Proofmark.csproj` — the C# library (`net10.0;net11.0`), NativeAOT- and trim-friendly
  (`IsAotCompatible`, `IsTrimmable`), with package validation and PublicAPI tracking.
- `src/Directory.Build.props` — package metadata, `0.0.0-dev` default version and `latest-all` analysis.
- `tests/Proofmark.Tests/Proofmark.Tests.csproj` — xUnit v3 tests.
- `tests/Proofmark.AotSmoke/Proofmark.AotSmoke.csproj` — NativeAOT smoke console app (`net10.0;net11.0`).
- `tests/Directory.Build.props` — test-only settings and the `UsePackedPackage` switch.
- `eng/build.cs` — the single Cake.Sdk build entry point (`#:sdk Cake.Sdk@7.0.0`).

## Commands

Build and test with the .NET 11 SDK pinned in `global.json`:

```bash
dotnet run eng/build.cs -- --target=CI
dotnet run eng/build.cs -- --target=Format
dotnet run eng/build.cs -- --target=Test
dotnet run eng/build.cs -- --target=Coverage
dotnet run eng/build.cs -- --target=Pack
dotnet run eng/build.cs -- --target=TestPacked
dotnet run eng/build.cs -- --target=AotSmoke
```

`Format` runs the full `dotnet format Proofmark.slnx --no-restore --verify-no-changes` check that CI uses.
`IL2026` and `IL3050` warnings are errors, so keep reflection out of AOT paths. Coverage is enforced at
100% line and branch on `[Proofmark]*` in the `Coverage` target.

## Build and release rules

- Versions are chosen at release time, never committed: source builds are `0.0.0-dev`; `.github/workflows/release.yml`
  takes a manual map of packages and versions (dry run by default) and tags each `<package>/v<version>`.
  Add a new package to `.github/release-packages.json`.
- Public API changes are tracked with `Microsoft.CodeAnalysis.PublicApiAnalyzers`; keep the single
  `src/Proofmark/PublicAPI.Shipped.txt` / `src/Proofmark/PublicAPI.Unshipped.txt` pair up to date.
- Suppress analyzer rules only per project or in `tests/Directory.Build.props`, one entry per rule with its reason.

## Working rules

- Keep commits conventional (`feat:`, `fix:`, `docs:`, `test:`, `chore:`), on a branch rebased
  onto `main`; history stays linear and pull requests are squash-merged.
- Keep scratch files, local databases and worktrees in `/temp/`, never in the tree.
- Keep `README.md`, `AGENTS.md` and `CONTRIBUTING.md` truthful as layers are added.
- This stage adds no engine code or parser dependency.
