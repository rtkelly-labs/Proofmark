# Contributing to Proofmark

Thank you for your interest in contributing to **Proofmark**! We welcome bug reports, feature suggestions, documentation improvements, and code contributions.

---

## Code of Conduct

All contributors and maintainers are expected to follow the [Code of Conduct](CODE_OF_CONDUCT.md) in all interactions.

---

## Development Workflow

We follow a strict, modern GitHub workflow across our repositories:

1. **Fork or Branch**:
   - Create a feature or bugfix branch using clear naming:
     - `feat/<feature-name>`
     - `fix/<bug-description>`
     - `docs/<doc-update>`
     - `chore/<maintenance-task>`

2. **Linear History & Rebase**:
   - We enforce a strictly linear history on `main`.
   - Before opening a PR or marking it ready for review, rebase your branch on latest `main`:
     ```bash
     git fetch origin
     git rebase origin/main
     ```

3. **Code Quality & Testing**:
   - Ensure your code passes all local linting, type checks, and automated tests.
   - For .NET projects, restore Paket first: `Directory.Build.props` imports the shared build files it restores.
     ```bash
     dotnet tool restore && dotnet paket restore
     dotnet build Proofmark.slnx --configuration Release
     dotnet test --project tests/Proofmark.Cel.Tests/Proofmark.Cel.Tests.csproj --configuration Release
     dotnet format Proofmark.slnx --no-restore --verify-no-changes
     dotnet run eng/build.cs -- --target=AotSmoke
     dotnet run eng/build.cs -- --target=TestPacked
     ```
   - The `eng/build.cs` targets run on net10.0, so they need the .NET 10 runtime next to the .NET 11 SDK.
   - Coverage must stay at 100% line and branch; [AGENTS.md](AGENTS.md) has the command CI runs.
   - A regression is one file in `tests/Proofmark.Regression.Tests/Cases/` with `expect:` lines; review and commit
     the `.received.txt` it produces as its `.verified.txt`. Suites run in a seeded order: CI passes the run number as
     `--seed`, `--seed N` repeats an order, and `--report-trx` records the seed of a run.
     `dotnet run eng/build.cs -- --target=Cultures` reruns the suites under tr-TR and de-DE.
   - `dotnet run eng/build.cs -- --target=Skeleton` packs Proofmark.Testing and builds `tests/Skeleton` (a library and
     its test project) against the package: a claim passes, an altered one fails at its doc line, an unbindable one
     fails the build with a PM code, or warns with `ProofmarkClaimSeverity=warning`; `tests/SkeletonCpm` runs it
     again under central package management. `PROOFMARK_UPDATE_PARITY=1` rewrites the Resultful parity counts.
   - `dotnet run eng/build.cs -- --target=Samples` runs `samples/` (sample libraries and their claims) against the
     packed Proofmark.Testing; `Generator.Tests`' `Samples/` counts every claim, pending ones included, and alters each
     passing one to prove it fails. `PROOFMARK_UPDATE_SAMPLES=1` rewrites `samples.ladder.txt`.
   - `dotnet run eng/build.cs -- --target=RealPackages` runs each real library in `realpackages/` through the packed
     Proofmark.Testing: its doc claims, fetched at a pinned commit into `artifacts/`, or `.claims` files about a package
     version its consumer pins exactly. It compares each member's `scoreboard.txt`:
     a claim that stops passing or a rung that falls fails it; an improvement fails a pull request until it is
     re-pinned with `PROOFMARK_UPDATE_PARITY=1`, and only warns on the weekly run. CI runs it weekly, on
     dispatch, and on pull requests labelled `real-packages` or changing `realpackages/` or the parity `.claims` files.
     [realpackages/README.md](realpackages/README.md) says how to add a library.
   - Proofmark dogfoods its notation. Claims in a member's `<code>` block in `src/Proofmark.Cel` are tests:
     `dotnet run eng/build.cs -- --target=DocTests` runs them against the packed packages (adding a claim raises the
     target's pinned count), and `Generator.Tests`' `Dogfood/` runs them in process, requires each to fail with PM0501
     when its value is altered, and holds `Dogfood/Self/*.claims` (pure CEL) to the Evaluator, the lowered C# and
     cel-conformance. `PROOFMARK_UPDATE_DOGFOOD=1` rewrites `dogfood.ladder.txt`. Each `docs/12-errors.md` PM01–PM04
     row's Example must give its Message exactly (`Catalogue.cs`).
   - Every fenced block in `docs/*.md` and `README.md` runs (`Generator.Tests`' `Docs/DocExamples`). Its info string is
     `<language> [fails | refuses PMxxxx... | from <path>]`, the language first for highlighters: `claims` (each claim
     passes), `claims refuses PM0527` (that code, at the line under a `# PM0527` comment or the only claim), `claims fails`
     (PM0501 or PM0502), `gherkin` (it reads as claims with no diagnostic; `gherkin refuses` as for claims), `csharp` (the
     page's library; its doc claims run, its `[assembly: ...]` lines register), `text` (the messages of the block above
     it) or `<language> from <path>` (its lines are a file CI builds or runs, in order). Any other block fails, and so
     does a page whose runnable blocks did not all run.
   - Hand-written source never uses `#pragma`. Generated output is the one exception: a claim whose C# uses an obsolete
     member is reported once as PM0528 at its doc line, and the generator wraps that claim's body alone in
     `#pragma warning disable`/`restore` for exactly the codes it reported (CS0612, CS0618). Any other warning reaches
     the user unchanged.
   - `tests/Proofmark.Architecture.Tests` holds the layering, CEL-engine isolation, InternalsVisibleTo, sealed-class,
     static-state and cached-model rules. The layers are declared once, in `LayerMap.cs` (each assembly's level,
     namespaces, references, foreign assemblies and seam into the engine), and the layering rules are generated from
     it. A new grant, layer edge, seam entry or changing static field is a decision: add it to the map or the rule's
     list with its reason in the same commit.
   - Allocation budgets (`AllocationBudgets.cs` in each suite, `LinearMacros`), the generator's caching tests (with
     binding on: `BoundCaching`) and retention gates are part of the suites. A change meant to cost more raises its
     budget in the same commit and says why. Timings come from `benchmarks.yml` (label a pull request `benchmarks` for
     a full run, which also times base against head in paired runs and flags a slowdown); don't gate on time. Each
     generator benchmark checks its work against `resultful.workload.txt` in setup; a generator change that moves
     those counts re-pins them with `PROOFMARK_UPDATE_PARITY=1`.
   - The parsers are fuzzed nightly with SharpFuzz and libFuzzer (`.github/workflows/fuzz.yml`; run it on a branch with
     `gh workflow run fuzz.yml --ref <branch> -f seconds=600 -f forks=2`). A crash's input is uploaded with the run;
     replay it on any machine, then add it as a regression case to the owning suite:
     ```bash
     dotnet run --project tests/Proofmark.Fuzz -c Release -f net11.0 -- replay gherkin path/to/crash-file
     ```

4. **Pull Requests**:
   - Fill out the PR template completely with linked issues and verification steps.
   - All pull requests are merged exclusively via **Squash and Merge**.

---

## Reporting Issues

- **Bug Reports**: Please use the [Bug Report](.github/ISSUE_TEMPLATE/bug_report.yml) form. Provide exact reproduction steps and system versions.
- **Feature Requests**: Please use the [Feature Request](.github/ISSUE_TEMPLATE/feature_request.yml) form.

Thank you for helping make Proofmark better!
